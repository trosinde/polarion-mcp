using System.Reflection;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Core.Tools;

namespace PolarionMcp.Server;

/// <summary>Maps the Core tool catalogue onto the MCP SDK's low-level handlers.</summary>
internal static class McpSetup
{
    public const string ServerName = "polarion-mcp";

    public static string Version =>
        typeof(McpSetup).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(McpSetup).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public static McpServerOptions CreateOptions(ToolExecutor executor) => new()
    {
        ServerInfo = new Implementation { Name = ServerName, Title = "Polarion (Polarion MCP Manager)", Version = Version },
        Capabilities = new ServerCapabilities { Tools = new ToolsCapability { ListChanged = true } },
        ServerInstructions = executor.Instructions(),
        Handlers = new McpServerHandlers
        {
            ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult
            {
                Tools = executor.VisibleTools().Select(ToProtocol).ToList(),
            }),
            CallToolHandler = async (request, ct) =>
            {
                var p = request.Params ?? throw new ArgumentException("Parameters missing.");
                var client = ClientNames.Display(request.Server.ClientInfo?.Name);
                var args = p.Arguments?.ToDictionary(kv => kv.Key, kv => kv.Value);
                var result = await executor.ExecuteAsync(p.Name, args, client, ct).ConfigureAwait(false);
                return new CallToolResult
                {
                    Content = [new TextContentBlock { Text = result.Text }],
                    IsError = result.IsError,
                };
            },
        },
    };

    public static Tool ToProtocol(ListedTool t) => new()
    {
        Name = t.Tool.Name,
        Description = $"{t.Description} [{t.Tool.Group.Display()}]",
        InputSchema = JsonSerializer.SerializeToElement(t.Schema),
        Annotations = new ToolAnnotations
        {
            ReadOnlyHint = !t.Tool.IsWrite,
            DestructiveHint = t.Tool.IsWrite,
            OpenWorldHint = true,
        },
    };
}
