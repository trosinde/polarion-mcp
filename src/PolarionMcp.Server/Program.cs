using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Server;
using PolarionMcp.Core;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Ipc;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Core.Polarion;
using PolarionMcp.Core.Tools;
using PolarionMcp.Server;

// stderr is read by MCP clients as UTF-8; stdout is owned by the MCP transport.
Console.SetError(new StreamWriter(Console.OpenStandardError(), new System.Text.UTF8Encoding(false)) { AutoFlush = true });

const string Usage = """
    Usage:  polarion-mcp --stdio
            polarion-mcp connection add|set-token|remove|list|test …
            polarion-mcp project types <connection>/<project> [--set <types> | --auto]
            polarion-mcp project write <connection>/<project> on|off
            polarion-mcp undo <job ID> [--yes]
            polarion-mcp probe <short name> [--out <folder>]
            polarion-mcp --version

    The server is started by an MCP client (Claude Code, Claude Desktop, OpenCode, VS Code).
    """;

if (args.Contains("--version"))
{
    Console.Error.WriteLine($"{McpSetup.ServerName} {McpSetup.Version}");
    return 0;
}

var command = args.FirstOrDefault();
if (command is not ("--stdio" or "connection" or "probe" or "project" or "undo"))
{
    Console.Error.WriteLine($"{McpSetup.ServerName} {McpSetup.Version} – MCP server for Polarion\n\n{Usage}");
    return 2;
}

var paths = AppPaths.Default();
ISecretProtector protector;
try
{
    protector = SecretProtectors.CreateDefault();
}
catch (PlatformNotSupportedException ex)
{
    Console.Error.WriteLine(ex.Message);
    if (command is not ("--stdio" or "project"))
    {
        return 3;
    }

    protector = new UnavailableSecretProtector(ex.Message);
}

var store = new ConnectionStore(paths, protector);
var clients = new PolarionClientFactory();
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

if (command == "connection")
{
    return await new ConnectionCommand(store, clients, ConnectionCommand.ReadTokenFromConsole, Console.Out, Console.Error)
        .RunAsync(args[1..], cts.Token);
}

if (command == "project")
{
    return new ProjectCommand(store, Console.Out, Console.Error).Run(args[1..]);
}

if (command == "undo")
{
    var undo = new UndoService(store, clients, new WriteJournal(paths, protector), new AuditLog(paths));
    return await new UndoCommand(undo, Console.ReadLine, Console.Out, Console.Error).RunAsync(args[1..], cts.Token);
}

if (command == "probe")
{
    var name = args.ElementAtOrDefault(1);
    var outIndex = Array.IndexOf(args, "--out");
    var connection = name is null ? null : store.Find(name);
    if (connection is null)
    {
        Console.Error.WriteLine(name is null ? Usage : $"Unknown connection “{name}”");
        return 2;
    }

    var client = clients.Create(connection, store.ReadToken(connection));
    var ok = await new Probe(client, Console.Out).RunAsync(outIndex > 0 ? args.ElementAtOrDefault(outIndex + 1) : null, cts.Token);
    return ok > 0 ? 0 : 1;
}

var audit = new AuditLog(paths);
try
{
    paths.EnsureCreated();
    audit.Cleanup();
    if (store.Connections.Count == 0)
    {
        Console.Error.WriteLine("Note: no Polarion connection set up – run `polarion-mcp connection add`.");
    }
}
catch (Exception ex) when (ex is ConfigurationException or IOException or UnauthorizedAccessException)
{
    // Keep stdout clean; the problem is reported again as a tool error on the first call.
    Console.Error.WriteLine($"Warning: {ex.Message}");
}

await using var manager = new ManagerChannel(new NamedPipeClientTransport(PipeNames.ForCurrentUser()), version: McpSetup.Version);
manager.Start();

var permissions = new PermissionStore(paths);
var settings = new PolarionMcp.Core.Settings.SettingsStore(paths);
var executor = new ToolExecutor(store, clients, audit, permissions, manager, settings: settings);
var options = McpSetup.CreateOptions(executor);

var transport = new StdioServerTransport(McpSetup.ServerName, NullLoggerFactory.Instance);
await using var server = McpServer.Create(transport, options, NullLoggerFactory.Instance);
using var monitor = ToolListMonitor.ForServer(executor, paths, server);
manager.ReloadRequested += monitor.Trigger;
manager.ExitRequested += () =>
{
    Console.Error.WriteLine("Polarion MCP Manager is installing an update – server is exiting.");
    cts.Cancel();
};

// Detection in the background (design D5): the stored result serves until it finishes.
_ = Task.Run(async () =>
{
    try
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        await executor.DetectAsync(null, limit.Token);
        await monitor.CheckAsync(cts.Token);
    }
    catch (Exception ex) when (ex is OperationCanceledException or IOException or ConfigurationException or TimeoutException)
    {
        Console.Error.WriteLine($"Detection at start incomplete: {ex.Message}");
    }

    // Types and link roles per project follow in the background (design D2): stale projects only,
    // saved every 20 projects; each save may change the schemas.
    try
    {
        await executor.DetectTypesAsync(null, staleOnly: true, monitor.CheckAsync, cts.Token);
    }
    catch (Exception ex) when (ex is OperationCanceledException or IOException or ConfigurationException or TimeoutException or PolarionException)
    {
        Console.Error.WriteLine($"Type detection incomplete: {ex.Message}");
    }
});

try
{
    await server.RunAsync(cts.Token);
}
catch (OperationCanceledException)
{
}

return 0;
