using System.Collections.ObjectModel;
using System.Globalization;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Polarion;
using PolarionMcp.Core.Tools;
using PolarionMcp.Manager.Core.Mvvm;

namespace PolarionMcp.Manager.Core.ViewModels;

/// <summary>One row of the log table, formatted for display.</summary>
public sealed record LogRow(string Time, string Client, string Tool, string Project, string Items, string Duration, string Result, AuditOutcome Outcome)
{
    /// <summary>The write job of the row, when it can be undone.</summary>
    public string? JobId { get; init; }

    public bool CanUndo => JobId is not null;

    public static LogRow From(AuditRecord r, bool withDate) => new(
        r.Time.ToLocalTime().ToString(withDate ? "yyyy-MM-dd HH:mm:ss" : "HH:mm:ss", CultureInfo.InvariantCulture),
        r.Client,
        r.Tool,
        r.Connection is null ? "" : r.Project is null ? r.Connection : $"{r.Connection} · {r.Project}",
        r.Items?.ToString("N0", CultureInfo.InvariantCulture).Replace(',', ' ') ?? "–",
        r.Outcome is AuditOutcome.Denied or AuditOutcome.Blocked or AuditOutcome.Pending ? "–" : (r.DurationMs / 1000.0).ToString("0.0 's'", CultureInfo.InvariantCulture),
        r.Result.Length > 0 ? r.Result : r.Outcome.ToString(),
        r.Outcome)
    {
        JobId = r.IsWrite && r.Outcome == AuditOutcome.Ok && r.Tool != UndoService.AuditTool && r.JobId is { } job ? job : null,
    };
}

/// <summary>View 6 "Log" (spec manager-app, "Log in the Manager"): metadata only, as stored.</summary>
public sealed class LogViewModel : ObservableObject
{
    public const string AllClients = "All clients";
    public const string AllProjects = "All projects";
    public static readonly IReadOnlyList<string> Periods = ["Today", "7 days", "30 days"];
    public static readonly IReadOnlyList<string> Results = ["All results", "Errors", "Denied / blocked", "Waiting"];

    private readonly ManagerContext _ctx;
    private string _period = Periods[0];
    private string _client = AllClients;
    private string _project = AllProjects;
    private string _result = Results[0];
    private string _summary = "";
    private string _message = "";
    private List<AuditRecord> _shown = [];
    private bool _loading;
    private LogRow? _selected;

    public LogViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        ExportCommand = new RelayCommand(Export);
        OpenFolderCommand = new RelayCommand(() => _ctx.Shell.OpenFolder(_ctx.Paths.LogsDirectory));
        UndoCommand = new AsyncCommand(UndoAsync, () => Selected?.CanUndo == true);
    }

    public LogRow? Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value))
            {
                UndoCommand.Refresh();
            }
        }
    }

    /// <summary>"Undo" for a write job: shows what changes back and asks first.</summary>
    public AsyncCommand UndoCommand { get; }

    private async Task UndoAsync()
    {
        if (Selected?.JobId is not { } jobId)
        {
            return;
        }

        try
        {
            var plan = await _ctx.Undo.PlanAsync(jobId, CancellationToken.None).ConfigureAwait(true);
            var lines = plan.Lines.Take(20).Select(l => l.Now is null && l.Back is null
                ? $"{l.Id} · {l.What}"
                : $"{l.Id} · {l.What}: {Short(l.Now)} → {Short(l.Back)}").ToList();
            if (plan.Lines.Count > 20)
            {
                lines.Add($"… and {plan.Lines.Count - 20} more");
            }

            lines.AddRange(plan.Skipped.Select(x => $"{x.Id} · left alone: {x.Reason}"));
            if (!plan.HasWork)
            {
                Message = $"Nothing to undo in {jobId}: " + string.Join("; ", plan.Skipped.Select(x => $"{x.Id} {x.Reason}"));
                return;
            }

            if (!_ctx.Shell.Confirm($"Undo job {jobId} in {plan.Entry.Project}?\n\n{string.Join("\n", lines)}"))
            {
                return;
            }

            var result = await _ctx.Undo.ExecuteAsync(plan, "Polarion MCP Manager", CancellationToken.None).ConfigureAwait(true);
            Message = $"Undo of {jobId}: {result.Undone} undone, {result.Failed.Count} failed, {result.Skipped.Count} left alone."
                + (result.Failed.Count > 0 ? " " + string.Join("; ", result.Failed.Select(f => $"{f.Id}: {f.Error}")) : "");
            Refresh();
        }
        catch (Exception ex) when (ex is ConfigurationException or PolarionException or SecretUnreadableException)
        {
            Message = ex is SecretUnreadableException ? SecretUnreadableException.ShortText : ex.Message;
        }
    }

    private static string Short(string? value) => value is null ? "(empty)" : value.Length > 60 ? value[..60] + "…" : value;

    public ObservableCollection<string> Clients { get; } = [AllClients];

    public ObservableCollection<string> Projects { get; } = [AllProjects];

    public ObservableCollection<LogRow> Rows { get; } = [];

    public string Period
    {
        get => _period;
        set => SetFilter(ref _period, value);
    }

    public string Client
    {
        get => _client;
        set => SetFilter(ref _client, value);
    }

    public string Project
    {
        get => _project;
        set => SetFilter(ref _project, value);
    }

    public string Result
    {
        get => _result;
        set => SetFilter(ref _result, value);
    }

    public string Summary
    {
        get => _summary;
        private set => Set(ref _summary, value);
    }

    public string Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    public RelayCommand ExportCommand { get; }

    public RelayCommand OpenFolderCommand { get; }

    /// <summary>The records the current filter shows, newest first.</summary>
    public IReadOnlyList<AuditRecord> Shown => _shown;

    public void Refresh()
    {
        var now = _ctx.Time.GetLocalNow();
        var start = new DateTimeOffset(now.Date, now.Offset).AddDays(Period switch { "7 days" => -6, "30 days" => -29, _ => 0 });
        var inPeriod = _ctx.Audit.Read(start, now.AddMinutes(1));

        _loading = true;
        try
        {
            Fill(Clients, AllClients, inPeriod.Select(r => r.Client), ref _client, nameof(Client));
            Fill(Projects, AllProjects, inPeriod.Where(r => r.Project is not null).Select(r => r.Project!), ref _project, nameof(Project));
        }
        finally
        {
            _loading = false;
        }

        _shown = inPeriod
            .Where(r => Client == AllClients || r.Client == Client)
            .Where(r => Project == AllProjects || r.Project == Project)
            .Where(r => Result switch
            {
                "Errors" => r.Outcome == AuditOutcome.Error,
                "Denied / blocked" => r.Outcome is AuditOutcome.Denied or AuditOutcome.Blocked,
                "Waiting" => r.Outcome == AuditOutcome.Pending,
                _ => true,
            })
            .OrderByDescending(r => r.Time)
            .ToList();

        Rows.Clear();
        foreach (var r in _shown)
        {
            Rows.Add(LogRow.From(r, withDate: Period != Periods[0]));
        }

        var requirements = _shown.Where(r => r.Tool == "polarion_get_requirements" && r.Outcome == AuditOutcome.Ok).Sum(r => r.Items ?? 0);
        var timed = _shown.Where(r => r.Outcome is AuditOutcome.Ok or AuditOutcome.Error).ToList();
        var avg = timed.Count == 0 ? "–" : (timed.Average(r => r.DurationMs) / 1000.0).ToString("0.0 's'", CultureInfo.InvariantCulture);
        Summary = $"{_shown.Count} calls · {requirements.ToString("N0", CultureInfo.InvariantCulture).Replace(',', ' ')} requirements read · avg. {avg}";
    }

    private void Export()
    {
        var name = $"polarion-mcp-log-{_ctx.Today:yyyyMMdd}.csv";
        if (_ctx.Shell.AskSaveCsvPath(name) is not { } path)
        {
            return;
        }

        try
        {
            AuditLog.ExportCsv(_shown.OrderBy(r => r.Time), path);
            Message = $"Exported {_shown.Count} calls to {path}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = $"Export failed: {ex.Message}";
        }
    }

    private void SetFilter(ref string field, string value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (value is not null && Set(ref field, value, name) && !_loading)
        {
            Refresh();
        }
    }

    private void Fill(ObservableCollection<string> items, string all, IEnumerable<string> values, ref string selected, string property)
    {
        var keep = selected;
        items.Clear();
        items.Add(all);
        foreach (var v in values.Where(v => v.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase))
        {
            items.Add(v);
        }

        if (!items.Contains(keep))
        {
            items.Add(keep);
        }

        selected = keep;
        OnPropertyChanged(property);
    }
}
