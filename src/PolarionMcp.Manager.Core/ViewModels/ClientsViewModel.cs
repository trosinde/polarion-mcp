using System.Collections.ObjectModel;
using PolarionMcp.Manager.Core.Mvvm;
using PolarionMcp.Manager.Core.Services;

namespace PolarionMcp.Manager.Core.ViewModels;

/// <summary>One MCP client in view 5 (spec client-setup).</summary>
public sealed class ClientItem : ObservableObject
{
    private McpClientState _state;
    private string _message = "";

    public ClientItem(McpClientKind kind, ClientsViewModel owner)
    {
        Kind = kind;
        var setup = owner.Setup;
        Snippet = setup.Snippet(kind);
        ConfigFile = setup.ConfigFile(kind);
        CopyCommand = new RelayCommand(() =>
        {
            owner.Shell.CopyText(Snippet);
            Message = "Copied.";
        });
        WriteCommand = new RelayCommand(() => owner.Run(this, () => setup.Write(kind), "Written. Restart the client to load the server."), () => CanWrite);
        RemoveCommand = new RelayCommand(() => owner.Run(this, () => setup.Remove(kind), "Removed."), () => CanWrite && State != McpClientState.NotSetUp);
    }

    public McpClientKind Kind { get; }

    public string Name => ClientSetupService.DisplayName(Kind);

    public string? ConfigFile { get; }

    /// <summary>The Manager writes the file itself (Claude Desktop, VS Code).</summary>
    public bool CanWrite => ConfigFile is not null;

    /// <summary>Command or JSON to copy.</summary>
    public string Snippet { get; }

    public string Hint => Kind switch
    {
        McpClientKind.ClaudeCode => "Run this command once in a terminal.",
        McpClientKind.OpenCodeWsl => "Add this to opencode.json in WSL.",
        _ => $"Adds the server to {Path.GetFileName(ConfigFile)} of this user. A backup is kept.",
    };

    public McpClientState State
    {
        get => _state;
        set
        {
            if (Set(ref _state, value))
            {
                OnPropertyChanged(nameof(StateText));
                RemoveCommand.Refresh();
            }
        }
    }

    public string StateText => State switch
    {
        McpClientState.Active => "active",
        McpClientState.SetUp => "set up",
        _ => CanWrite ? "not set up" : "copy to set up",
    };

    public string Message
    {
        get => _message;
        set => Set(ref _message, value);
    }

    public RelayCommand CopyCommand { get; }

    public RelayCommand WriteCommand { get; }

    public RelayCommand RemoveCommand { get; }
}

/// <summary>View 5 "MCP clients".</summary>
public sealed class ClientsViewModel : ObservableObject
{
    private readonly ManagerContext _ctx;

    public ClientsViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        foreach (var kind in Enum.GetValues<McpClientKind>())
        {
            Items.Add(new ClientItem(kind, this));
        }

        CopyPathCommand = new RelayCommand(() => ctx.Shell.CopyText(ServerExe));
    }

    /// <summary>Copies the path of polarion-mcp.exe.</summary>
    public RelayCommand CopyPathCommand { get; }

    public ClientSetupService Setup => _ctx.ClientSetup;

    public Services.IShell Shell => _ctx.Shell;

    public ObservableCollection<ClientItem> Items { get; } = [];

    public string ServerExe => _ctx.ClientSetup.ServerExe;

    public void Refresh()
    {
        var active = _ctx.Host.Instances.Select(i => i.ClientName.ToLowerInvariant()).ToList();
        foreach (var item in Items)
        {
            var isActive = active.Any(a => Matches(item.Kind, a));
            item.State = isActive ? McpClientState.Active : Setup.IsConfigured(item.Kind) ? McpClientState.SetUp : McpClientState.NotSetUp;
        }
    }

    internal void Run(ClientItem item, Action action, string done)
    {
        try
        {
            action();
            item.Message = done;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            item.Message = ex.Message;
        }

        Refresh();
    }

    /// <summary>Client names as MCP clients report them in <c>initialize</c>.</summary>
    private static bool Matches(McpClientKind kind, string clientName) => kind switch
    {
        McpClientKind.ClaudeCode => clientName.Contains("claude-code", StringComparison.Ordinal) || clientName == "claude code",
        McpClientKind.ClaudeDesktop => clientName.Contains("claude-ai", StringComparison.Ordinal) || clientName.Contains("claude desktop", StringComparison.Ordinal),
        McpClientKind.VsCode => clientName.Contains("visual studio code", StringComparison.Ordinal) || clientName.Contains("vscode", StringComparison.Ordinal),
        _ => clientName.Contains("opencode", StringComparison.Ordinal),
    };
}
