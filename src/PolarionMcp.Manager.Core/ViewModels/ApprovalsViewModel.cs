using PolarionMcp.Core.Ipc;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Core.Tools;
using PolarionMcp.Manager.Core.Mvvm;

namespace PolarionMcp.Manager.Core.ViewModels;

/// <summary>
/// The approval window (spec approval-flow, "Approval window"): one request at a time, the others
/// wait; the countdown runs to the request's expiry, the server's timeout stays authoritative.
/// </summary>
public sealed class ApprovalsViewModel : ObservableObject
{
    private readonly ManagerContext _ctx;
    private ApprovalRequest? _current;
    private int _waiting;
    private string _countdown = "";
    private string _whyAsked = "";

    public ApprovalsViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        AllowCommand = new AsyncCommand(() => DecideAsync(true), () => Current is not null);
        DenyCommand = new AsyncCommand(() => DecideAsync(false), () => Current is not null);
        ctx.Host.ApprovalRequested += (_, _) => ctx.Ui.Post(Refresh);
        ctx.Host.ApprovalClosed += (_, _) => ctx.Ui.Post(Refresh);
    }

    /// <summary>The window should show (true) or close (false).</summary>
    public event EventHandler<bool>? VisibilityRequested;

    public ApprovalRequest? Current
    {
        get => _current;
        private set
        {
            if (Set(ref _current, value))
            {
                OnPropertyChanged(nameof(HasRequest));
                OnPropertyChanged(nameof(Title));
                OnPropertyChanged(nameof(Tool));
                OnPropertyChanged(nameof(Scope));
                OnPropertyChanged(nameof(Summary));
                OnPropertyChanged(nameof(Changes));
                OnPropertyChanged(nameof(HasChanges));
                AllowCommand.Refresh();
                DenyCommand.Refresh();
            }
        }
    }

    public bool HasRequest => Current is not null;

    public string Title => Current?.Title ?? "";

    public string Tool => Current?.Tool ?? "";

    public string Scope => Current is null ? "" : string.Join(" · ", new[] { Current.Connection, Current.Project }.Where(x => !string.IsNullOrEmpty(x)));

    public string Summary => Current?.Summary ?? "";

    /// <summary>Per change "REQ-12 · status: draft → approved" (write tools).</summary>
    public IReadOnlyList<string> Changes => Current?.Changes is { } c
        ? [.. c.Select(x => x.Old is null && x.New is null ? $"{x.Item} · {x.Field}" : $"{x.Item} · {x.Field}: {x.Old ?? "(empty)"} → {x.New ?? "(empty)"}")]
        : [];

    public bool HasChanges => Current?.Changes is { Count: > 0 };

    public string WhyAsked
    {
        get => _whyAsked;
        private set => Set(ref _whyAsked, value);
    }

    /// <summary>Requests behind the current one.</summary>
    public int Waiting
    {
        get => _waiting;
        private set
        {
            if (Set(ref _waiting, value))
            {
                OnPropertyChanged(nameof(WaitingText));
            }
        }
    }

    public string WaitingText => Waiting == 0 ? "" : $"{Waiting} more waiting";

    /// <summary>"Denied automatically in 1:24".</summary>
    public string Countdown
    {
        get => _countdown;
        private set => Set(ref _countdown, value);
    }

    public AsyncCommand AllowCommand { get; }

    public AsyncCommand DenyCommand { get; }

    /// <summary>Takes the oldest pending request, or closes the window when none is left.</summary>
    public void Refresh()
    {
        var pending = _ctx.Host.PendingApprovals;
        var next = Current is not null && pending.Any(p => p.RequestId == Current.RequestId) ? Current : (pending.Count > 0 ? pending[0] : null);
        Current = next;
        Waiting = Math.Max(0, pending.Count - (next is null ? 0 : 1));
        WhyAsked = next is null ? "" : Why(next);
        Tick();
        VisibilityRequested?.Invoke(this, next is not null);
    }

    /// <summary>Updates the countdown; the window calls it every second.</summary>
    public void Tick()
    {
        if (Current is null)
        {
            Countdown = "";
            return;
        }

        var left = Current.ExpiresAt - _ctx.Time.GetUtcNow();
        if (left < TimeSpan.Zero)
        {
            left = TimeSpan.Zero;
        }

        Countdown = $"Denied automatically in {(int)left.TotalMinutes}:{left.Seconds:00}";
    }

    private async Task DecideAsync(bool approved)
    {
        if (Current is { } request)
        {
            await _ctx.Host.RespondAsync(request.RequestId, approved);
            _ctx.Ui.Post(Refresh);
        }
    }

    /// <summary>Which level set Ask, from the current permissions.json.</summary>
    private string Why(ApprovalRequest r)
    {
        var tool = ToolCatalog.All.FirstOrDefault(t => t.Name == r.Tool);
        if (tool is null)
        {
            return "";
        }

        var s = _ctx.Permissions.Get();
        var group = tool.Group.Display();
        if (r.Connection is { } c && r.Project is { } p && s.Projects.TryGetValue(PermissionSettings.ProjectKey(c, p), out var proj))
        {
            if (proj.Tools.ContainsKey(r.Tool))
            {
                return $"{r.Tool} is set to Ask for {p}";
            }

            if (proj.Groups.ContainsKey(tool.Group))
            {
                return $"{group} is set to Ask for {p}";
            }
        }

        if (r.Connection is { } conn && s.Connections.TryGetValue(conn, out var cl))
        {
            if (cl.Tools.ContainsKey(r.Tool))
            {
                return $"{r.Tool} is set to Ask for {conn}";
            }

            if (cl.Groups.ContainsKey(tool.Group))
            {
                return $"{group} is set to Ask for {conn}";
            }
        }

        return s.Global.Tools.ContainsKey(r.Tool) ? $"{r.Tool} is set to Ask" : $"{group} is set to Ask";
    }
}
