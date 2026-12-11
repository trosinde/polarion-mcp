using System.Collections.ObjectModel;
using PolarionMcp.Manager.Core.Mvvm;

namespace PolarionMcp.Manager.Core.ViewModels;

/// <summary>The pages of the main window, in the order of the navigation.</summary>
public enum Page
{
    Overview,
    Connections,
    Projects,
    Permissions,
    Clients,
    Log,
}

/// <summary>One entry of the navigation: page, title and icon name (as in the AzDO MCP Manager).</summary>
public sealed record NavItem(Page Page, string Title, string Icon);

/// <summary>The state of one connection in the tray menu.</summary>
public sealed record TrayConnection(string Text, bool Ok);

/// <summary>Tray icon tooltip and menu (spec manager-app, "Tray menu").</summary>
public sealed class TrayViewModel : ObservableObject
{
    private readonly ManagerContext _ctx;
    private string _tooltip = "Polarion MCP";
    private int _openApprovals;
    private bool _autostart;
    private string _message = "";

    public TrayViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        _autostart = ctx.Autostart.IsEnabled;
        StopAllCommand = new AsyncCommand(async () =>
        {
            var n = await _ctx.Host.RequestServersExitAsync(TimeSpan.FromSeconds(5));
            _ctx.Ui.Post(() =>
            {
                Message = $"Asked {n} server instance(s) to exit.";
                StoppedAll?.Invoke(this, EventArgs.Empty);
            });
        });
    }

    /// <summary>Raised after "Stop all server instances" so the views refresh.</summary>
    public event EventHandler? StoppedAll;

    public ObservableCollection<TrayConnection> Connections { get; } = [];

    public string Tooltip
    {
        get => _tooltip;
        private set => Set(ref _tooltip, value);
    }

    public int OpenApprovals
    {
        get => _openApprovals;
        private set
        {
            if (Set(ref _openApprovals, value))
            {
                OnPropertyChanged(nameof(HasOpenApprovals));
                OnPropertyChanged(nameof(ShowApprovalText));
            }
        }
    }

    public bool HasOpenApprovals => OpenApprovals > 0;

    public string ShowApprovalText => $"Show open approval ({OpenApprovals})";

    /// <summary>"Start with Windows": writes the HKCU Run value at once.</summary>
    public bool Autostart
    {
        get => _autostart;
        set
        {
            if (_autostart == value)
            {
                return;
            }

            try
            {
                _ctx.Autostart.SetEnabled(value);
                _autostart = value;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                Message = $"Start with Windows could not be changed: {ex.Message}";
            }

            OnPropertyChanged();
        }
    }

    public string Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    public AsyncCommand StopAllCommand { get; }

    public void Refresh()
    {
        var clients = _ctx.Host.Instances.Select(i => i.ClientName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        OpenApprovals = _ctx.Host.PendingApprovals.Count;
        var parts = new List<string> { "Polarion MCP" };
        parts.Add(_ctx.Host.IsPaused ? "paused" : clients == 1 ? "1 active client" : $"{clients} active clients");
        if (OpenApprovals > 0)
        {
            parts.Add(OpenApprovals == 1 ? "1 open approval" : $"{OpenApprovals} open approvals");
        }

        Tooltip = string.Join(" · ", parts);
        Connections.Clear();
        foreach (var c in _ctx.Store.Connections)
        {
            var row = ConnectionRow.From(c, _ctx.Today);
            Connections.Add(new TrayConnection($"{row.ShortName}: {row.Status} · token {row.TokenText}", row.Ok && row.TokenLevel is not PolarionMcp.Core.Connections.ExpiryLevel.Red));
        }
    }
}

/// <summary>Steps of the first-start wizard.</summary>
public enum FirstStartStep
{
    Connection,
    Clients,
    Done,
}

/// <summary>First-start wizard (spec manager-app, "First start"): the same test as "Connections &amp; tokens".</summary>
public sealed class FirstStartViewModel : ObservableObject
{
    private FirstStartStep _step = FirstStartStep.Connection;

    public FirstStartViewModel(ManagerContext ctx)
    {
        Connection = new ConnectionsViewModel(ctx);
        Clients = new ClientsViewModel(ctx);
        Connection.Load();
        Connection.SaveCommand.Completed += (_, _) =>
        {
            if (ctx.Store.Connections.Count > 0 && !Connection.Failed)
            {
                Clients.Refresh();
                Step = FirstStartStep.Clients;
            }
        };
        NextCommand = new RelayCommand(() => Step = Step == FirstStartStep.Clients ? FirstStartStep.Done : Step, () => Step == FirstStartStep.Clients);
        SkipCommand = new RelayCommand(() => Closed?.Invoke(this, EventArgs.Empty));
        FinishCommand = new RelayCommand(() => Closed?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>The wizard should close.</summary>
    public event EventHandler? Closed;

    public ConnectionsViewModel Connection { get; }

    public ClientsViewModel Clients { get; }

    public FirstStartStep Step
    {
        get => _step;
        private set
        {
            if (Set(ref _step, value))
            {
                OnPropertyChanged(nameof(StepIndex));
                NextCommand.Refresh();
            }
        }
    }

    public int StepIndex => (int)Step;

    public RelayCommand NextCommand { get; }

    /// <summary>"Skip, set up later": closes without saving.</summary>
    public RelayCommand SkipCommand { get; }

    public RelayCommand FinishCommand { get; }
}

/// <summary>The main window: navigation and the view models of all pages.</summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly ManagerContext _ctx;
    private Page _page = Page.Overview;

    public MainViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        DataFolder = ctx.Paths.Root;
        Clients = new ClientsViewModel(ctx);
        Overview = new OverviewViewModel(ctx, Clients);
        Connections = new ConnectionsViewModel(ctx);
        Projects = new ProjectsViewModel(ctx);
        Permissions = new PermissionsViewModel(ctx);
        Log = new LogViewModel(ctx);
        Approvals = new ApprovalsViewModel(ctx);
        Tray = new TrayViewModel(ctx);
        NavigateCommand = new RelayCommand(p =>
        {
            if (p is Page page || (p is string s && Enum.TryParse(s, out page)))
            {
                Page = page;
            }
        });

        ctx.Host.Changed += (_, _) => ctx.Ui.Post(RefreshLive);
        ctx.Host.ApprovalRequested += (_, _) => ctx.Ui.Post(RefreshLive);
        ctx.Host.ApprovalClosed += (_, _) => ctx.Ui.Post(RefreshLive);
        ctx.DataChanged += (_, _) => ctx.Ui.Post(RefreshData);
        Tray.StoppedAll += (_, _) => RefreshLive();
    }

    public ManagerContext Context => _ctx;

    public bool NeedsFirstStart => _ctx.Store.Connections.Count == 0;

    public Page Page
    {
        get => _page;
        set
        {
            if (Set(ref _page, value))
            {
                OnPropertyChanged(nameof(CurrentNav));
                LoadPage(value);
            }
        }
    }

    /// <summary>The navigation entries, in order.</summary>
    public IReadOnlyList<NavItem> NavItems { get; } =
    [
        new(Page.Overview, "Overview", "home"),
        new(Page.Connections, "Connections & tokens", "key"),
        new(Page.Projects, "Projects & fields", "folder"),
        new(Page.Permissions, "Tools & permissions", "shield"),
        new(Page.Clients, "MCP clients", "monitor"),
        new(Page.Log, "Log", "list"),
    ];

    /// <summary>The selected navigation entry; selecting one switches the page.</summary>
    public NavItem CurrentNav
    {
        get => NavItems.First(n => n.Page == Page);
        set
        {
            if (value is not null)
            {
                Page = value.Page;
            }
        }
    }

    public OverviewViewModel Overview { get; }

    public ConnectionsViewModel Connections { get; }

    public ProjectsViewModel Projects { get; }

    public PermissionsViewModel Permissions { get; }

    public ClientsViewModel Clients { get; }

    public LogViewModel Log { get; }

    public ApprovalsViewModel Approvals { get; }

    public TrayViewModel Tray { get; }

    public RelayCommand NavigateCommand { get; }

    /// <summary>Shown in the navigation footer; screenshots replace it with a placeholder.</summary>
    public string DataFolder { get; set; } = "";

    /// <summary>Loads everything; the app calls it once at start.</summary>
    public void Load()
    {
        Connections.Load();
        Projects.Load();
        Permissions.Load();
        Log.Refresh();
        RefreshLive();
    }

    /// <summary>Reloads the page that is shown (the window calls it when it is activated).</summary>
    public void LoadPage(Page page)
    {
        switch (page)
        {
            case Page.Overview: Overview.Refresh(); break;
            case Page.Connections: Connections.Load(); break;
            case Page.Projects: Projects.Load(); break;
            case Page.Permissions: Permissions.Load(); break;
            case Page.Clients: Clients.Refresh(); break;
            case Page.Log: Log.Refresh(); break;
        }
    }

    private void RefreshLive()
    {
        Overview.Refresh();
        Tray.Refresh();
        if (Page == Page.Log)
        {
            Log.Refresh();
        }
    }

    private void RefreshData()
    {
        Overview.Refresh();
        Tray.Refresh();
        if (Page != Page.Connections)
        {
            Connections.Load();
        }

        if (Page != Page.Projects)
        {
            Projects.Load();
        }

        if (Page != Page.Permissions)
        {
            Permissions.Load();
        }
    }
}
