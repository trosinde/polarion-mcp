using System.Collections.ObjectModel;
using PolarionMcp.Core.Audit;
using PolarionMcp.Manager.Core.Mvvm;

namespace PolarionMcp.Manager.Core.ViewModels;

/// <summary>View 1 "Overview" (spec manager-app, "Overview").</summary>
public sealed class OverviewViewModel : ObservableObject
{
    private readonly ManagerContext _ctx;
    private string _serverState = "";
    private bool _paused;
    private int _callsToday;
    private int _requirementsToday;
    private int _errors;
    private string _latestError = "";
    private int _openApprovals;

    public OverviewViewModel(ManagerContext ctx, ClientsViewModel clients)
    {
        _ctx = ctx;
        Clients = clients;
        PauseCommand = new AsyncCommand(async () => { await ctx.Host.PauseAsync(); ctx.Ui.Post(Refresh); }, () => !Paused);
        ResumeCommand = new AsyncCommand(async () => { await ctx.Host.ResumeAsync(); ctx.Ui.Post(Refresh); }, () => Paused);
    }

    public ObservableCollection<ConnectionRow> Connections { get; } = [];

    public ClientsViewModel Clients { get; }

    public string ServerState
    {
        get => _serverState;
        private set => Set(ref _serverState, value);
    }

    public bool Paused
    {
        get => _paused;
        private set
        {
            if (Set(ref _paused, value))
            {
                PauseCommand.Refresh();
                ResumeCommand.Refresh();
            }
        }
    }

    public int CallsToday
    {
        get => _callsToday;
        private set => Set(ref _callsToday, value);
    }

    public int RequirementsReadToday
    {
        get => _requirementsToday;
        private set => Set(ref _requirementsToday, value);
    }

    public int ErrorsLast24Hours
    {
        get => _errors;
        private set => Set(ref _errors, value);
    }

    public string LatestError
    {
        get => _latestError;
        private set => Set(ref _latestError, value);
    }

    public int OpenApprovals
    {
        get => _openApprovals;
        private set => Set(ref _openApprovals, value);
    }

    public AsyncCommand PauseCommand { get; }

    public AsyncCommand ResumeCommand { get; }

    public void Refresh()
    {
        var instances = _ctx.Host.Instances.Count;
        Paused = _ctx.Host.IsPaused;
        ServerState = (instances, Paused) switch
        {
            (0, _) => "No MCP server running",
            (_, true) => $"MCP server paused · {instances} instance(s)",
            _ => $"MCP server running · {instances} instance(s)",
        };

        Connections.Clear();
        foreach (var c in _ctx.Store.Connections)
        {
            Connections.Add(ConnectionRow.From(c, _ctx.Today));
        }

        var now = _ctx.Time.GetLocalNow();
        var startOfDay = new DateTimeOffset(now.Date, now.Offset);
        var records = _ctx.Audit.Read(now.AddHours(-24) < startOfDay ? now.AddHours(-24) : startOfDay, now.AddMinutes(1));
        var today = records.Where(r => r.Time >= startOfDay).ToList();
        CallsToday = today.Count;
        RequirementsReadToday = today.Where(r => r.Tool == "polarion_get_requirements" && r.Outcome == AuditOutcome.Ok).Sum(r => r.Items ?? 0);
        var errors = records.Where(r => r.Time >= now.AddHours(-24) && r.Outcome == AuditOutcome.Error).OrderBy(r => r.Time).ToList();
        ErrorsLast24Hours = errors.Count;
        LatestError = errors.LastOrDefault() is { } e ? $"{e.Result} in {e.Project ?? e.Connection ?? e.Tool}" : "";
        OpenApprovals = _ctx.Host.PendingApprovals.Count;
        Clients.Refresh();
    }
}
