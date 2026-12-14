using System.Collections.ObjectModel;
using PolarionMcp.Core.Connections;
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

/// <summary>Status level of the tray icon and of one tray menu line.</summary>
public enum TrayLevel
{
    Ok,
    Warning,
    Error,
}

/// <summary>One connection in the tray menu: status dot, short name and a hint on the right ("Token in 4 days").</summary>
public sealed record TrayConnection(string Name, TrayLevel Level, string Hint);

/// <summary>Tray icon, tooltip and menu – the same form as in every MCP server of the family (spec manager-app, "Tray menu").</summary>
public sealed class TrayViewModel : ObservableObject
{
    public const string AppName = "Polarion MCP Manager";

    private readonly ManagerContext _ctx;
    private readonly Dictionary<string, DateOnly> _reminded = new(StringComparer.OrdinalIgnoreCase);
    private string _tooltip = AppName;
    private string _status = "Server ready · no client active";
    private TrayLevel _overallLevel;
    private int _openApprovals;
    private bool _autostart;
    private string _message = "";

    public TrayViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        _autostart = ctx.Autostart.IsEnabled;
        StopAllCommand = new AsyncCommand(async () =>
        {
            if (_ctx.Host.IsPaused)
            {
                await _ctx.Host.ResumeAsync();
            }
            else
            {
                await _ctx.Host.PauseAsync();
            }

            _ctx.Ui.Post(() =>
            {
                Refresh();
                StoppedAll?.Invoke(this, EventArgs.Empty);
            });
        });
    }

    /// <summary>Raised after "Stop all server instances" or "Resume all server instances" so the views refresh.</summary>
    public event EventHandler? StoppedAll;

    public ObservableCollection<TrayConnection> Connections { get; } = [];

    /// <summary>"Polarion MCP Manager – Server running · 1 client active" or "… – Open approvals (1)".</summary>
    public string Tooltip
    {
        get => _tooltip;
        private set => Set(ref _tooltip, value);
    }

    /// <summary>Header line: "Server running · 2 clients active", "Server ready · no client active" or "Server paused".</summary>
    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    /// <summary>Worst state of the connections; an open approval or a pause makes it at least Warning.</summary>
    public TrayLevel OverallLevel
    {
        get => _overallLevel;
        private set => Set(ref _overallLevel, value);
    }

    public bool IsStopped => _ctx.Host.IsPaused;

    public string StopMenuText => _ctx.Host.IsPaused ? "Resume all server instances" : "Stop all server instances";

    public int OpenApprovals
    {
        get => _openApprovals;
        private set
        {
            if (Set(ref _openApprovals, value))
            {
                OnPropertyChanged(nameof(HasOpenApprovals));
                OnPropertyChanged(nameof(PendingMenuText));
            }
        }
    }

    public bool HasOpenApprovals => OpenApprovals > 0;

    /// <summary>Always shown, also with 0.</summary>
    public string PendingMenuText => $"Open approvals ({OpenApprovals})";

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
        Status = _ctx.Host.IsPaused
            ? "Server paused"
            : clients switch
            {
                0 => "Server ready · no client active",
                1 => "Server running · 1 client active",
                _ => $"Server running · {clients} clients active",
            };

        Connections.Clear();
        var worst = TrayLevel.Ok;
        foreach (var c in _ctx.Store.Connections)
        {
            var row = ConnectionRow.From(c, _ctx.Today);
            var level = !row.Ok || row.TokenLevel == ExpiryLevel.Red ? TrayLevel.Error
                : row.TokenLevel == ExpiryLevel.Yellow ? TrayLevel.Warning
                : TrayLevel.Ok;
            var hint = level == TrayLevel.Error && !row.Ok ? row.Status : "Token " + row.TokenText;
            Connections.Add(new TrayConnection(row.ShortName, level, hint));
            worst = (TrayLevel)Math.Max((int)worst, (int)level);
        }

        if ((OpenApprovals > 0 || _ctx.Host.IsPaused) && worst == TrayLevel.Ok)
        {
            worst = TrayLevel.Warning;
        }

        OverallLevel = worst;
        Tooltip = OpenApprovals > 0 ? $"{AppName} – {PendingMenuText}" : $"{AppName} – {Status}";
        OnPropertyChanged(nameof(IsStopped));
        OnPropertyChanged(nameof(StopMenuText));
    }

    /// <summary>
    /// Token reminders for the tray balloon: each connection whose token expires soon or has expired, at most once per
    /// day and connection.
    /// </summary>
    public IReadOnlyList<string> DueReminders()
    {
        var today = _ctx.Today;
        var due = new List<string>();
        foreach (var c in _ctx.Store.Connections)
        {
            var expiry = ExpiryStatus.For(c, today);
            if (expiry.Level is not (ExpiryLevel.Yellow or ExpiryLevel.Red)
                || (_reminded.TryGetValue(c.ShortName, out var last) && last == today))
            {
                continue;
            }

            _reminded[c.ShortName] = today;
            due.Add($"Token for {c.ShortName}: {expiry.Text}");
        }

        return due;
    }
}

/// <summary>The main window: navigation and the view models of all pages.</summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly ManagerContext _ctx;
    private string _footerVersion = "";
    private RelayCommand? _footerVersionCommand;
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

    /// <summary>Opens "Connections &amp; tokens" with the given connection selected (click on a tray menu line).</summary>
    public void ShowConnection(string shortName)
    {
        Page = Page.Connections;
        Connections.Load(shortName);
    }

    public ManagerContext Context => _ctx;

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

    /// <summary>Footer link with version and update state ("v0.3.0 · Check for updates", "v0.3.0 · Update to 0.4.0 available").</summary>
    public string FooterVersion
    {
        get => _footerVersion;
        set => Set(ref _footerVersion, value);
    }

    /// <summary>Click on the footer version: the app checks for updates or offers the available one.</summary>
    public RelayCommand FooterVersionCommand => _footerVersionCommand ??= new RelayCommand(() => FooterVersionClicked?.Invoke(this, EventArgs.Empty));

    public event EventHandler? FooterVersionClicked;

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
