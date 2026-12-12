using System.Collections.ObjectModel;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Polarion;
using PolarionMcp.Manager.Core.Mvvm;

namespace PolarionMcp.Manager.Core.ViewModels;

/// <summary>
/// View 2 "Connections &amp; tokens" (spec manager-app, "Connections in the Manager"): the same rules
/// and test as the command line; a stored token is never shown.
/// </summary>
public sealed class ConnectionsViewModel : ObservableObject
{
    public const string TokenLabel = "Personal access token (stored encrypted, cannot be shown again)";

    private readonly ManagerContext _ctx;
    private ConnectionRow? _selected;
    private bool _isNew = true;
    private string _shortName = "";
    private string _url = "";
    private string _project = "";
    private string _token = "";
    private DateTime? _expires;
    private string _message = "";
    private bool _failed;
    private IReadOnlyList<string> _report = [];

    public ConnectionsViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        NewCommand = new RelayCommand(StartNew);
        SaveCommand = new AsyncCommand(SaveAsync, () => IsNew ? ShortName.Length > 0 && Url.Length > 0 && Token.Length > 0 : Token.Length > 0);
        TestCommand = new AsyncCommand(TestAsync, () => !IsNew && Selected is not null);
        RemoveCommand = new RelayCommand(Remove, () => !IsNew && Selected is not null);
        AddProjectCommand = new AsyncCommand(AddProjectAsync, () => !IsNew && Selected is not null && Project.Length > 0);
        SaveCommand.Failed += (_, ex) => ShowError(ex);
        AddProjectCommand.Failed += (_, ex) => ShowError(ex);
        TestCommand.Failed += (_, ex) => ShowError(ex);
    }

    /// <summary>Raised when the token field must be emptied (the view owns the PasswordBox).</summary>
    public event EventHandler? TokenCleared;

    public ObservableCollection<ConnectionRow> Items { get; } = [];

    public ConnectionRow? Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value) && value is not null)
            {
                IsNew = false;
                ShortName = value.ShortName;
                Url = value.Url;
                Expires = _ctx.Store.Find(value.ShortName)?.TokenExpires?.ToDateTime(TimeOnly.MinValue);
                Report = _ctx.Store.Find(value.ShortName) is { } c ? ConnectionService.ReportLines(c, _ctx.Today) : [];
                Project = "";
                ClearToken();
                Message = "";
            }

            Refresh();
        }
    }

    public bool IsNew
    {
        get => _isNew;
        private set
        {
            if (Set(ref _isNew, value))
            {
                OnPropertyChanged(nameof(SaveText));
                Refresh();
            }
        }
    }

    public string SaveText => IsNew ? "Test and save" : "Replace token";

    public string ShortName
    {
        get => _shortName;
        set
        {
            if (Set(ref _shortName, value.Trim()))
            {
                Refresh();
            }
        }
    }

    public string Url
    {
        get => _url;
        set
        {
            if (Set(ref _url, value.Trim()))
            {
                Refresh();
            }
        }
    }

    /// <summary>
    /// A project ID or project URL: named when the token may not list projects. Saved with a new
    /// connection, or added to the selected one with "Add project".
    /// </summary>
    public string Project
    {
        get => _project;
        set
        {
            if (Set(ref _project, value.Trim()))
            {
                Refresh();
            }
        }
    }

    /// <summary>Only what the user typed now; set by the view's PasswordBox, never filled from the store.</summary>
    public string Token
    {
        get => _token;
        set
        {
            if (Set(ref _token, value))
            {
                Refresh();
            }
        }
    }

    public DateTime? Expires
    {
        get => _expires;
        set => Set(ref _expires, value);
    }

    public string Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    public bool Failed
    {
        get => _failed;
        private set => Set(ref _failed, value);
    }

    /// <summary>The connection test report, line by line, as the command line prints it.</summary>
    public IReadOnlyList<string> Report
    {
        get => _report;
        private set => Set(ref _report, value);
    }

    public RelayCommand NewCommand { get; }

    public AsyncCommand SaveCommand { get; }

    public AsyncCommand TestCommand { get; }

    public RelayCommand RemoveCommand { get; }

    public AsyncCommand AddProjectCommand { get; }

    public void Load(string? select = null)
    {
        var keep = select ?? Selected?.ShortName;
        Items.Clear();
        foreach (var c in _ctx.Store.Connections)
        {
            Items.Add(ConnectionRow.From(c, _ctx.Today));
        }

        var match = Items.FirstOrDefault(i => string.Equals(i.ShortName, keep, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            _selected = null;
            Selected = match;
        }
        else if (Items.Count > 0)
        {
            Selected = Items[0];
        }
        else
        {
            StartNew();
        }
    }

    public void StartNew()
    {
        _selected = null;
        OnPropertyChanged(nameof(Selected));
        IsNew = true;
        ShortName = Items.Count == 0 ? "POLARION" : "";
        Url = "";
        Project = "";
        Expires = null;
        Report = [];
        Message = "";
        ClearToken();
    }

    private async Task SaveAsync()
    {
        Message = "Testing …";
        Failed = false;
        var expires = Expires is { } e ? DateOnly.FromDateTime(e) : (DateOnly?)null;
        var result = IsNew
            ? await _ctx.Connections.AddAsync(ShortName, Url, Token, expires, CancellationToken.None, Project.Length > 0 ? [Project] : null)
            : await _ctx.Connections.SetTokenAsync(ShortName, Token, expires, CancellationToken.None);
        var success = IsNew ? $"Saved {result.Connection?.ShortName ?? ShortName}." : $"Token of {ShortName} replaced.";
        if (result.Ok)
        {
            ClearToken();
            Load(result.Connection!.ShortName);
            _ctx.NotifyDataChanged();
        }

        Show(result, success);
    }

    private async Task TestAsync()
    {
        Message = "Testing …";
        Failed = false;
        var result = await _ctx.Connections.TestAsync(Selected!.ShortName, CancellationToken.None);
        Load(Selected?.ShortName);
        _ctx.NotifyDataChanged();
        Show(result, result.Ok ? "Connection test passed." : "Connection test failed.");
    }

    private async Task AddProjectAsync()
    {
        Message = "Testing …";
        Failed = false;
        var id = ConnectionRules.ProjectFromUrl(Project) ?? Project;
        var name = Selected!.ShortName;
        var result = await _ctx.Connections.AddProjectAsync(name, Project, CancellationToken.None);
        Load(name);
        _ctx.NotifyDataChanged();
        Show(result, $"Project {id} added to {name}.");
    }

    private void Remove()
    {
        var name = Selected!.ShortName;
        if (!_ctx.Shell.Confirm($"Remove {name} with its token and project settings?"))
        {
            return;
        }

        _ctx.Store.Remove(name);
        _selected = null;
        Load();
        Message = $"Removed {name}.";
        _ctx.NotifyDataChanged();
    }

    private void Show(ConnectionResult result, string success)
    {
        Failed = !result.Ok;
        var lines = result.Errors.Count > 0 ? result.Errors : [success, .. result.Warnings];
        Message = string.Join(Environment.NewLine, lines);
        if (result.Connection is { } c)
        {
            Report = ConnectionService.ReportLines(_ctx.Store.Find(c.ShortName) ?? c, _ctx.Today);
        }
    }

    private void ShowError(Exception ex)
    {
        Failed = true;
        Message = ex switch
        {
            ConfigurationException or PolarionException => ex.Message,
            HttpRequestException or TaskCanceledException => "Server unreachable",
            _ => ex.Message,
        };
    }

    private void ClearToken()
    {
        _token = "";
        OnPropertyChanged(nameof(Token));
        TokenCleared?.Invoke(this, EventArgs.Empty);
        Refresh();
    }

    private void Refresh()
    {
        SaveCommand?.Refresh();
        TestCommand?.Refresh();
        RemoveCommand?.Refresh();
        AddProjectCommand?.Refresh();
    }
}
