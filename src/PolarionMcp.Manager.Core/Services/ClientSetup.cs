using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PolarionMcp.Manager.Core.Services;

public enum McpClientKind
{
    ClaudeCode,
    ClaudeDesktop,
    VsCode,
    OpenCodeWsl,
}

public enum McpClientState
{
    NotSetUp,
    SetUp,
    Active,
}

/// <summary>Where the clients keep their configuration for the current user.</summary>
public sealed record ClientLocations(string ClaudeDesktopConfig, string VsCodeConfig)
{
    public static ClientLocations ForCurrentUser()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return new(Path.Combine(appData, "Claude", "claude_desktop_config.json"), Path.Combine(appData, "Code", "User", "mcp.json"));
    }
}

/// <summary>
/// Registers <c>polarion-mcp.exe</c> in MCP clients (spec client-setup): only the program path and
/// <c>--stdio</c>, never a token; other entries stay; a backup is written first.
/// </summary>
public sealed class ClientSetupService(string serverExe, ClientLocations locations)
{
    public const string ServerName = "polarion";

    public const string InvalidJson = "The configuration file is not valid JSON – nothing changed";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public string ServerExe { get; } = serverExe;

    public ClientLocations Locations { get; } = locations;

    public static string DisplayName(McpClientKind kind) => kind switch
    {
        McpClientKind.ClaudeCode => "Claude Code",
        McpClientKind.ClaudeDesktop => "Claude Desktop",
        McpClientKind.VsCode => "VS Code / Copilot",
        _ => "OpenCode (WSL)",
    };

    /// <summary>The configuration file the Manager writes, or null for clients set up by copying.</summary>
    public string? ConfigFile(McpClientKind kind) => kind switch
    {
        McpClientKind.ClaudeDesktop => Locations.ClaudeDesktopConfig,
        McpClientKind.VsCode => Locations.VsCodeConfig,
        _ => null,
    };

    public string ClaudeCodeCommand => $"claude mcp add --scope user {ServerName} -- \"{ServerExe}\" --stdio";

    public string OpenCodeSnippet =>
        new JsonObject
        {
            ["mcp"] = new JsonObject
            {
                [ServerName] = new JsonObject { ["type"] = "local", ["command"] = new JsonArray(WslPath(ServerExe), "--stdio") },
            },
        }.ToJsonString(Indented);

    /// <summary>The JSON entry for a client whose file the Manager writes.</summary>
    public string Snippet(McpClientKind kind) => kind switch
    {
        McpClientKind.ClaudeDesktop => new JsonObject { ["mcpServers"] = new JsonObject { [ServerName] = Entry(kind) } }.ToJsonString(Indented),
        McpClientKind.VsCode => new JsonObject { ["servers"] = new JsonObject { [ServerName] = Entry(kind) } }.ToJsonString(Indented),
        McpClientKind.ClaudeCode => ClaudeCodeCommand,
        _ => OpenCodeSnippet,
    };

    /// <summary>"set up" when the client's file names our server; Claude Code and OpenCode cannot be read.</summary>
    public bool IsConfigured(McpClientKind kind)
    {
        if (ConfigFile(kind) is not { } file || !File.Exists(file))
        {
            return false;
        }

        try
        {
            var root = JsonNode.Parse(File.ReadAllText(file), documentOptions: new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var servers = root?[SectionName(kind)] as JsonObject;
            return servers is not null && servers.Any(s => NamesServer(s.Value));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Adds or replaces the <c>polarion</c> entry; keeps a backup of the old file.</summary>
    /// <exception cref="InvalidOperationException">The file is not valid JSON; nothing changed.</exception>
    public void Write(McpClientKind kind)
    {
        var file = ConfigFile(kind) ?? throw new InvalidOperationException($"{DisplayName(kind)} is set up by copying");
        var root = Load(file);
        var section = root[SectionName(kind)] as JsonObject;
        if (section is null)
        {
            section = [];
            root[SectionName(kind)] = section;
        }

        section[ServerName] = Entry(kind);
        Save(file, root);
    }

    /// <summary>Removes the <c>polarion</c> entry the Manager wrote; other entries stay.</summary>
    public void Remove(McpClientKind kind)
    {
        var file = ConfigFile(kind) ?? throw new InvalidOperationException($"{DisplayName(kind)} is set up by copying");
        if (!File.Exists(file))
        {
            return;
        }

        var root = Load(file);
        if (root[SectionName(kind)] is JsonObject section && section.Remove(ServerName))
        {
            Save(file, root);
        }
    }

    /// <summary><c>C:\Users\x\…</c> as WSL sees it: <c>/mnt/c/Users/x/…</c>.</summary>
    public static string WslPath(string windowsPath)
    {
        if (windowsPath.Length >= 3 && windowsPath[1] == ':' && windowsPath[2] is '\\' or '/')
        {
            return $"/mnt/{char.ToLowerInvariant(windowsPath[0])}/{windowsPath[3..].Replace('\\', '/')}";
        }

        return windowsPath.Replace('\\', '/');
    }

    private static string SectionName(McpClientKind kind) => kind == McpClientKind.VsCode ? "servers" : "mcpServers";

    private JsonObject Entry(McpClientKind kind)
    {
        var entry = new JsonObject();
        if (kind == McpClientKind.VsCode)
        {
            entry["type"] = "stdio";
        }

        entry["command"] = ServerExe;
        entry["args"] = new JsonArray("--stdio");
        return entry;
    }

    private bool NamesServer(JsonNode? entry) =>
        entry?["command"] is JsonValue v && v.TryGetValue<string>(out var command)
        && string.Equals(Path.GetFullPath(command), Path.GetFullPath(ServerExe), StringComparison.OrdinalIgnoreCase);

    private static JsonObject Load(string file)
    {
        if (!File.Exists(file) || new FileInfo(file).Length == 0)
        {
            return [];
        }

        try
        {
            return JsonNode.Parse(File.ReadAllText(file), documentOptions: new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                ?? throw new InvalidOperationException(InvalidJson);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(InvalidJson, ex);
        }
    }

    private static void Save(string file, JsonObject root)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        if (File.Exists(file))
        {
            File.Copy(file, file + ".bak", overwrite: true);
        }

        var temp = file + ".tmp";
        File.WriteAllText(temp, root.ToJsonString(Indented) + Environment.NewLine, new UTF8Encoding(false));
        File.Move(temp, file, overwrite: true);
    }
}
