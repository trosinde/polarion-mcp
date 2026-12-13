using System.Collections.ObjectModel;
using System.Windows.Input;
using PolarionMcp.Manager.Core.Mvvm;
using PolarionMcp.Manager.Core.Services;

namespace PolarionMcp.Manager.Core.ViewModels;

/// <summary>A status pill; <see cref="Color"/> is the pill colour name: Green, Yellow, Red or Grey.</summary>
public sealed record ClientPill(string Text, string Color);

/// <summary>A button on a side of a tool card.</summary>
public sealed record ClientAction(string Text, ICommand Command, bool IsPrimary = false);

/// <summary>One side of a tool card: the command-line or the desktop variant of a tool (design D1).</summary>
public sealed class ClientCard : ObservableObject
{
    private ClientPill _status = new("not set up", "Grey");
    private string? _warning;
    private bool _isPromptOpen;
    private bool _isWsl;
    private string _testQuestion = "";

    public ClientCard(McpClientKind? kind, string name, bool isDesktop)
    {
        Kind = kind;
        Name = name;
        IsDesktop = isDesktop;
        TogglePromptCommand = new RelayCommand(() => IsPromptOpen = !IsPromptOpen);
    }

    /// <summary>The client this side configures; null for OpenCode Desktop, which has no configuration of its own.</summary>
    public McpClientKind? Kind { get; }

    public string Name { get; }

    public bool IsDesktop { get; }

    public string Badge => IsDesktop ? "Desktop" : "CLI";

    public ClientPill Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    /// <summary>Hint when the side needs attention (file faulty, entry twice, CLI missing).</summary>
    public string? Warning
    {
        get => _warning;
        set => Set(ref _warning, value);
    }

    /// <summary>True for OpenCode Desktop: no entry, no prompt, only status and explanation.</summary>
    public bool IsInfoOnly => Kind is null;

    public bool HasPrompt => !IsInfoOnly;

    /// <summary>OpenCode only: the switch "Windows | WSL".</summary>
    public bool HasPlatformSwitch { get; init; }

    /// <summary>OpenCode only: show the WSL variant (entry with /mnt/… path, WSL prompt).</summary>
    public bool IsWsl
    {
        get => _isWsl;
        set
        {
            if (Set(ref _isWsl, value))
            {
                OnPropertyChanged(nameof(IsWindows));
                OnPropertyChanged(nameof(Location));
                OnPropertyChanged(nameof(Snippet));
                OnPropertyChanged(nameof(Prompt));
                OnPropertyChanged(nameof(Actions));
                PlatformChanged?.Invoke();
            }
        }
    }

    public bool IsWindows => !_isWsl;

    public RelayCommand? ShowWindowsCommand { get; init; }

    public RelayCommand? ShowWslCommand { get; init; }

    /// <summary>Raised when "Windows | WSL" changes, so the page can refresh the status.</summary>
    public Action? PlatformChanged { get; set; }

    public string WindowsLocation { get; init; } = "";

    public string WslLocation { get; init; } = "";

    public string Location => _isWsl ? WslLocation : WindowsLocation;

    public string? WindowsSnippet { get; init; }

    public string? WslSnippet { get; init; }

    /// <summary>Command or JSON entry; null when the side has none.</summary>
    public string? Snippet => _isWsl ? WslSnippet : WindowsSnippet;

    public string WindowsPrompt { get; init; } = "";

    public string WslPrompt { get; init; } = "";

    public string Prompt => _isWsl ? WslPrompt : WindowsPrompt;

    public string PromptTarget { get; init; } = "";

    /// <summary>Question to ask after the client restart; refreshed with the connections (design D7).</summary>
    public string TestQuestion
    {
        get => _testQuestion;
        set => Set(ref _testQuestion, value);
    }

    public RelayCommand? CopyPromptCommand { get; init; }

    /// <summary>The prompt text is folded by default; "Copy prompt" works either way.</summary>
    public bool IsPromptOpen
    {
        get => _isPromptOpen;
        set
        {
            if (Set(ref _isPromptOpen, value))
            {
                OnPropertyChanged(nameof(PromptToggleText));
            }
        }
    }

    public string PromptToggleText => _isPromptOpen ? "Hide prompt" : "Show prompt";

    public RelayCommand TogglePromptCommand { get; }

    public ObservableCollection<ClientAction> WindowsActions { get; } = [];

    public ObservableCollection<ClientAction> WslActions { get; } = [];

    public ObservableCollection<ClientAction> Actions => _isWsl ? WslActions : WindowsActions;
}

/// <summary>One tool (Claude, GitHub Copilot, OpenCode) with a toggle between its CLI and desktop side.</summary>
public sealed class ToolCard : ObservableObject
{
    private bool _isDesktop;

    public ToolCard(string name, ClientCard cli, ClientCard desktop)
    {
        Name = name;
        Cli = cli;
        Desktop = desktop;
        ShowCliCommand = new RelayCommand(() => IsDesktop = false);
        ShowDesktopCommand = new RelayCommand(() => IsDesktop = true);
    }

    public string Name { get; }

    public ClientCard Cli { get; }

    public ClientCard Desktop { get; }

    /// <summary>False: the command-line side is shown (default).</summary>
    public bool IsDesktop
    {
        get => _isDesktop;
        set
        {
            if (Set(ref _isDesktop, value))
            {
                OnPropertyChanged(nameof(IsCli));
                OnPropertyChanged(nameof(Active));
            }
        }
    }

    public bool IsCli => !_isDesktop;

    public ClientCard Active => _isDesktop ? Desktop : Cli;

    public RelayCommand ShowCliCommand { get; }

    public RelayCommand ShowDesktopCommand { get; }
}

/// <summary>One client in the Overview: "active", "set up" or "not set up" (design D9).</summary>
public sealed class ClientItem(McpClientKind kind) : ObservableObject
{
    private McpClientState _state;

    public McpClientKind Kind { get; } = kind;

    public string Name => ClientSetupService.DisplayName(Kind);

    public McpClientState State
    {
        get => _state;
        set
        {
            if (Set(ref _state, value))
            {
                OnPropertyChanged(nameof(StateText));
            }
        }
    }

    public string StateText => State switch
    {
        McpClientState.Active => "active",
        McpClientState.SetUp => "set up",
        _ => "not set up",
    };
}

/// <summary>View 5 "Connect MCP clients" (spec client-setup, manager-app "MCP clients page").</summary>
public sealed class ClientsViewModel : ObservableObject
{
    public const string Intro = "Pick CLI or Desktop per tool and copy the setup prompt into it – the tool adds the server to its own configuration. Tokens stay in your user profile, never in a client configuration.";
    public const string PathNote = "The path stays the same after updates. Every change makes a backup of the client file first.";
    public const string PortablePathNote = "Portable: the path changes when the folder is moved – then add the server again. Every change makes a backup of the client file first.";
    public const string OpenCodeDesktopText = "No config of its own: uses the configuration of the OpenCode server it connects to (Windows or WSL).";
    public const string ServerCommand = "polarion-mcp.exe --stdio";

    private readonly ManagerContext _ctx;

    public ClientsViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        var setup = ctx.ClientSetup;
        var locations = setup.Locations;
        RelayCommand Copy(Func<string> text) => new(() => _ctx.Shell.CopyText(text()));

        ClientCard Side(McpClientKind kind, string name, bool desktop, string location, string snippet) => new(kind, name, desktop)
        {
            WindowsLocation = location,
            WindowsSnippet = snippet,
            WindowsPrompt = setup.Prompt(kind),
            PromptTarget = ClientSetupService.PromptTarget(kind),
            CopyPromptCommand = Copy(() => setup.Prompt(kind)),
        };

        var claudeCode = Side(McpClientKind.ClaudeCode, "Claude Code", false,
            "User scope · registered with the claude command line", setup.ClaudeCodeCommand);
        var run = new AsyncCommand(RunClaudeCodeAsync);
        run.Failed += (_, ex) => _ctx.Shell.ShowError("Error", ex.Message);
        claudeCode.WindowsActions.Add(new("Run", run, true));
        claudeCode.WindowsActions.Add(new("Copy command", Copy(() => setup.ClaudeCodeCommand)));

        var claudeDesktop = Side(McpClientKind.ClaudeDesktop, "Claude Desktop", true,
            $"{setup.DisplayPath(locations.ClaudeDesktopConfig)} · “mcpServers”", ClientSetupService.EntryText(setup.ClaudeDesktopEntry()));
        claudeDesktop.WindowsActions.Add(new("Write to config", new RelayCommand(() => Write(setup.WriteClaudeDesktop)), true));

        var copilotCli = Side(McpClientKind.CopilotCli, "Copilot CLI", false,
            $"{setup.DisplayPath(locations.CopilotCliConfig)} · “mcpServers”", setup.CopilotCliCommand);
        copilotCli.WindowsActions.Add(new("Write to config", new RelayCommand(() => Write(setup.WriteCopilotCli)), true));
        copilotCli.WindowsActions.Add(new("Copy command", Copy(() => setup.CopilotCliCommand)));

        var vscode = Side(McpClientKind.VsCode, "VS Code", true,
            $"{setup.DisplayPath(locations.VsCodeUserConfig)} · “servers”", ClientSetupService.EntryText(setup.VsCodeEntry()));
        vscode.WindowsActions.Add(new("User mcp.json", new RelayCommand(() => Write(() => setup.WriteVsCode())), true));
        vscode.WindowsActions.Add(new("Workspace .vscode/mcp.json …", new RelayCommand(WriteWorkspace)));

        var windowsSnippet = ClientSetupService.EntryText(setup.OpenCodeEntry());
        var wslSnippet = ClientSetupService.EntryText(setup.OpenCodeWslEntry());
        ClientCard? openCodeRef = null;
        var openCode = new ClientCard(McpClientKind.OpenCode, "OpenCode", false)
        {
            HasPlatformSwitch = true,
            WindowsLocation = setup.DisplayPath(locations.OpenCodeConfig),
            WslLocation = ClientSetupService.OpenCodeWslConfig + " (in WSL) · the Manager cannot write into WSL",
            WindowsSnippet = windowsSnippet,
            WslSnippet = wslSnippet,
            WindowsPrompt = setup.Prompt(McpClientKind.OpenCode),
            WslPrompt = setup.Prompt(McpClientKind.OpenCodeWsl),
            PromptTarget = ClientSetupService.PromptTarget(McpClientKind.OpenCode),
            CopyPromptCommand = Copy(() => openCodeRef!.Prompt),
            ShowWindowsCommand = new RelayCommand(() => openCodeRef!.IsWsl = false),
            ShowWslCommand = new RelayCommand(() => openCodeRef!.IsWsl = true),
        };
        openCodeRef = openCode;
        openCode.PlatformChanged = Refresh;
        openCode.WindowsActions.Add(new("Write to config", new RelayCommand(() => Write(() => setup.WriteOpenCode())), true));
        openCode.WindowsActions.Add(new("Copy JSON", Copy(() => windowsSnippet)));
        openCode.WslActions.Add(new("Copy JSON", Copy(() => wslSnippet), true));

        var openCodeDesktop = new ClientCard(null, "OpenCode Desktop", true) { WindowsLocation = OpenCodeDesktopText };
        openCodeDesktop.WindowsActions.Add(new("Copy config path", Copy(() => locations.OpenCodeConfig)));

        Tools =
        [
            new ToolCard("Claude", claudeCode, claudeDesktop),
            new ToolCard("GitHub Copilot", copilotCli, vscode),
            new ToolCard("OpenCode", openCode, openCodeDesktop),
        ];
        Cards = [claudeCode, claudeDesktop, copilotCli, vscode, openCode];
        foreach (var kind in new[] { McpClientKind.ClaudeCode, McpClientKind.ClaudeDesktop, McpClientKind.CopilotCli, McpClientKind.VsCode, McpClientKind.OpenCode })
        {
            Items.Add(new ClientItem(kind));
        }

        CopyPathCommand = Copy(() => setup.ServerExe);
        Refresh();
    }

    /// <summary>The three tool cards shown on the page.</summary>
    public IReadOnlyList<ToolCard> Tools { get; }

    /// <summary>All sides that configure a client (without OpenCode Desktop), in page order.</summary>
    public IReadOnlyList<ClientCard> Cards { get; }

    /// <summary>The five clients for the Overview, with "active" from the running server instances.</summary>
    public ObservableCollection<ClientItem> Items { get; } = [];

    public string PathNoteText => _ctx.ClientSetup.IsInstalled ? PathNote : PortablePathNote;

    public string ServerExe => _ctx.ClientSetup.ServerExe;

    public string ExeDisplayPath => _ctx.ClientSetup.ServerExeDisplayPath;

    /// <summary>Copies the path of polarion-mcp.exe.</summary>
    public RelayCommand CopyPathCommand { get; }

    /// <summary>
    /// The first visible project of the first connection, in the order of connections.json, for the test
    /// question; null without one (design D7).
    /// </summary>
    public string? TestProject
    {
        get
        {
            var connections = _ctx.Store.Connections;
            return connections.Count == 0 ? null : connections[0].Projects.Find(p => p.Visible)?.Id;
        }
    }

    public void Refresh()
    {
        var setup = _ctx.ClientSetup;
        var test = ClientSetupService.TestQuestion(TestProject);
        var states = setup.DetectAll();
        foreach (var state in states)
        {
            var card = Cards.First(c => c.Kind == state.Kind);
            card.Status = StatusOf(card, state);
            card.Warning = state.Problem ?? state.Warning;
            if (state.Kind == McpClientKind.CopilotCli && card.Warning is null && ClientSetupService.FindCopilotCli() is null)
            {
                card.Warning = ClientSetupService.CopilotCliMissing;
            }

            card.TestQuestion = test;
        }

        var openCode = Tools[2].Cli;
        Tools[2].Desktop.Status = new ClientPill("uses OpenCode config", openCode.IsWsl ? "Grey" : openCode.Status.Color switch
        {
            "Green" => "Green",
            "Yellow" => "Yellow",
            _ => "Grey",
        });

        var active = _ctx.Host.Instances.Select(i => i.ClientName.ToLowerInvariant()).ToList();
        foreach (var item in Items)
        {
            var configured = states.First(s => s.Kind == item.Kind).IsConfigured;
            item.State = active.Any(a => Matches(item.Kind, a)) ? McpClientState.Active
                : configured ? McpClientState.SetUp
                : McpClientState.NotSetUp;
        }
    }

    private static ClientPill StatusOf(ClientCard card, ClientState state)
    {
        if (card.IsWsl)
        {
            return new("copy to set up", "Grey");
        }

        if (state.Problem is not null)
        {
            return new("File faulty", "Red");
        }

        if (state.Warning is not null)
        {
            return new("check", "Yellow");
        }

        if (!state.IsConfigured)
        {
            return new("not set up", "Grey");
        }

        return new(state.Detail is null ? "set up" : "set up · " + state.Detail, "Green");
    }

    private void Write(Func<WriteResult> write)
    {
        try
        {
            var result = write();
            _ctx.Shell.ShowInfo("Added", result.BackupPath is null
                ? $"Added to\n{result.Path}\n\nRestart the client so it loads the server."
                : $"Added to\n{result.Path}\n\nBackup: {Path.GetFileName(result.BackupPath)}\nRestart the client so it loads the server.");
        }
        catch (ClientConfigException ex)
        {
            _ctx.Shell.ShowError("Not added", $"The file was not changed.\n{ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ctx.Shell.ShowError("Not added", ex.Message);
        }

        Refresh();
    }

    private void WriteWorkspace()
    {
        var folder = _ctx.Shell.PickFolder("Choose workspace folder");
        if (folder is not null)
        {
            Write(() => _ctx.ClientSetup.WriteVsCode(folder));
        }
    }

    private async Task RunClaudeCodeAsync()
    {
        var (ok, output) = await _ctx.ClientSetup.RunClaudeCodeAsync().ConfigureAwait(true);
        if (ok)
        {
            _ctx.Shell.ShowInfo("Claude Code", string.IsNullOrWhiteSpace(output) ? "Added." : output);
        }
        else
        {
            _ctx.Shell.ShowError("Claude Code", output);
        }

        Refresh();
    }

    /// <summary>Client names as MCP clients report them in <c>initialize</c>.</summary>
    private static bool Matches(McpClientKind kind, string clientName) => kind switch
    {
        McpClientKind.ClaudeCode => clientName.Contains("claude-code", StringComparison.Ordinal) || clientName == "claude code",
        McpClientKind.ClaudeDesktop => clientName.Contains("claude-ai", StringComparison.Ordinal) || clientName.Contains("claude desktop", StringComparison.Ordinal),
        McpClientKind.VsCode => clientName.Contains("visual studio code", StringComparison.Ordinal) || clientName.Contains("vscode", StringComparison.Ordinal),
        McpClientKind.CopilotCli => clientName.Contains("copilot", StringComparison.Ordinal) && !clientName.Contains("vscode", StringComparison.Ordinal),
        _ => clientName.Contains("opencode", StringComparison.Ordinal),
    };
}
