using System.Diagnostics;
using System.Text.Json.Nodes;

namespace PolarionMcp.Manager.Core.Services;

/// <summary>
/// The MCP clients the Manager knows (spec client-setup). <see cref="OpenCodeWsl"/> is the WSL variant of
/// the OpenCode side: entry and prompt of its own, but no card and no detection.
/// </summary>
public enum McpClientKind
{
    ClaudeCode,
    ClaudeDesktop,
    VsCode,
    OpenCodeWsl,
    CopilotCli,
    OpenCode,
}

/// <summary>State of a client in the Overview: "active" needs a running server instance of that client.</summary>
public enum McpClientState
{
    NotSetUp,
    SetUp,
    Active,
}

/// <summary>OpenCode 1.x keeps servers directly under "mcp", 2.x under "mcp" → "servers".</summary>
public enum OpenCodeFormat
{
    V1,
    V2,
}

/// <summary>What the detection found in a client's file.</summary>
public sealed record ClientState(McpClientKind Kind, bool IsConfigured, string ConfigPath, string? Problem = null, string? Warning = null, string? Detail = null);

/// <summary>The file written and its backup (null when the file was new).</summary>
public sealed record WriteResult(string Path, string? BackupPath);

/// <summary>The roots all client files are derived from, so tests can use temporary folders (design D3).</summary>
public sealed record ClientLocations(string UserProfile, string AppData, string LocalAppData)
{
    public static ClientLocations ForCurrentUser() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    public string ClaudeDesktopConfig => Path.Join(AppData, "Claude", "claude_desktop_config.json");

    public string ClaudeCodeConfig => Path.Join(UserProfile, ".claude.json");

    public string CopilotCliConfig => Path.Join(UserProfile, ".copilot", "mcp-config.json");

    public string VsCodeUserConfig => Path.Join(AppData, "Code", "User", "mcp.json");

    /// <summary><c>opencode.jsonc</c>, or <c>opencode.json</c> when only that one exists.</summary>
    public string OpenCodeConfig
    {
        get
        {
            var dir = Path.Join(UserProfile, ".config", "opencode");
            var json = Path.Join(dir, "opencode.json");
            return File.Exists(json) && !File.Exists(Path.Join(dir, "opencode.jsonc")) ? json : Path.Join(dir, "opencode.jsonc");
        }
    }
}

/// <summary>
/// Registers <c>polarion-mcp.exe</c> in MCP clients (spec client-setup): writes only the <c>polarion</c> entry,
/// keeps everything else including comments, backs the file up first and never writes a token or URL.
/// Taken over from AzDO MCP (change unify-client-setup).
/// </summary>
public sealed class ClientSetupService(string serverExe, ClientLocations locations, TimeProvider? time = null)
{
    public const string ServerName = "polarion";

    public const string OpenCodeWslConfig = "~/.config/opencode/opencode.json";

    public const string OpenCodeDuplicateWarning = "“polarion” is under “mcp” and under “mcp” → “servers” – keep one";

    public const string CopilotCliMissing = "Copilot CLI (“copilot”) not found on PATH – copy the command or write the file.";

    public const string ClaudeCliMissing = "Claude Code CLI (“claude”) not found. Copy the command and run it in a terminal.";

    private const string FileRules = "Make a backup copy of the file first, change nothing else (no tokens, headers or other servers either) and keep the JSON valid.";

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public string ServerExe { get; } = serverExe;

    public ClientLocations Locations { get; } = locations;

    /// <summary>False for the portable ZIP and development builds: the path changes when the folder moves.</summary>
    public bool IsInstalled { get; init; } = true;

    /// <summary>The program path with <c>%LOCALAPPDATA%</c> in place of the user's folder, as the page shows it.</summary>
    public string ServerExeDisplayPath
    {
        get
        {
            var shown = DisplayPath(ServerExe);
            return shown.StartsWith("%LOCALAPPDATA%", StringComparison.Ordinal) ? shown : ServerExe;
        }
    }

    /// <summary>
    /// A client file as the page shows it: <c>%APPDATA%\…</c> or <c>%USERPROFILE%\…</c> in place of the user's
    /// folders, as the manual writes them.
    /// </summary>
    public string DisplayPath(string path)
    {
        foreach (var (root, name) in new[] { (Locations.AppData, "%APPDATA%"), (Locations.LocalAppData, "%LOCALAPPDATA%"), (Locations.UserProfile, "%USERPROFILE%") })
        {
            var r = root.TrimEnd('\\', '/');
            if (r.Length > 0 && path.Length > r.Length && path.StartsWith(r, StringComparison.OrdinalIgnoreCase) && path[r.Length] is '\\' or '/')
            {
                return name + path[r.Length..];
            }
        }

        return path;
    }

    public static string DisplayName(McpClientKind kind) => kind switch
    {
        McpClientKind.ClaudeCode => "Claude Code",
        McpClientKind.ClaudeDesktop => "Claude Desktop",
        McpClientKind.VsCode => "VS Code / Copilot",
        McpClientKind.CopilotCli => "GitHub Copilot CLI",
        McpClientKind.OpenCode => "OpenCode",
        _ => "OpenCode (WSL)",
    };

    /// <summary>The program path as seen from WSL: <c>C:\Users\…</c> → <c>/mnt/c/Users/…</c>.</summary>
    public string OpenCodeWslExePath => WslPath(ServerExe);

    public static string WslPath(string windowsPath)
    {
        if (windowsPath.Length >= 3 && char.IsAsciiLetter(windowsPath[0]) && windowsPath[1] == ':' && windowsPath[2] is '\\' or '/')
        {
            return "/mnt/" + char.ToLowerInvariant(windowsPath[0]) + windowsPath[2..].Replace('\\', '/');
        }

        return windowsPath.Replace('\\', '/');
    }

    public static string VsCodeWorkspaceConfig(string folder) => Path.Join(folder, ".vscode", "mcp.json");

    /// <summary>Command for Claude Code (user scope).</summary>
    public string ClaudeCodeCommand => $"claude mcp add --scope user {ServerName} -- \"{ServerExe}\" --stdio";

    /// <summary>Command for GitHub Copilot CLI (user configuration).</summary>
    public string CopilotCliCommand => $"copilot mcp add {ServerName} -- \"{ServerExe}\" --stdio";

    /// <summary>The five clients the Manager can see, in page order (without OpenCode in WSL).</summary>
    public IReadOnlyList<ClientState> DetectAll() =>
        [Detect(McpClientKind.ClaudeCode), Detect(McpClientKind.ClaudeDesktop), Detect(McpClientKind.CopilotCli), Detect(McpClientKind.VsCode), Detect(McpClientKind.OpenCode)];

    public ClientState Detect(McpClientKind kind)
    {
        var path = kind switch
        {
            McpClientKind.ClaudeCode => Locations.ClaudeCodeConfig,
            McpClientKind.ClaudeDesktop => Locations.ClaudeDesktopConfig,
            McpClientKind.CopilotCli => Locations.CopilotCliConfig,
            McpClientKind.OpenCode => Locations.OpenCodeConfig,
            McpClientKind.VsCode => Locations.VsCodeUserConfig,
            _ => OpenCodeWslConfig,
        };

        if (kind == McpClientKind.OpenCodeWsl || !File.Exists(path))
        {
            return new(kind, false, path);
        }

        try
        {
            var root = JsoncEditor.Parse(File.ReadAllText(path));
            if (kind == McpClientKind.OpenCode)
            {
                return DetectOpenCode(root, path);
            }

            var entry = kind == McpClientKind.VsCode ? root?["servers"]?[ServerName] : root?["mcpServers"]?[ServerName];
            return new(kind, PointsToServer(entry), path);
        }
        catch (Exception ex) when (ex is ClientConfigException or IOException or InvalidOperationException)
        {
            return new(kind, false, path, ex.Message);
        }
    }

    /// <summary>"set up" for the Overview; true when the client's file has a <c>polarion</c> entry.</summary>
    public bool IsConfigured(McpClientKind kind) => Detect(kind).IsConfigured;

    private static bool PointsToServer(JsonNode? entry) =>
        entry is not null && entry.ToJsonString().Contains("polarion-mcp", StringComparison.OrdinalIgnoreCase);

    private static ClientState DetectOpenCode(JsonNode? root, string path)
    {
        var format = OpenCodeFormatOf(root);
        var direct = PointsToServer(root?["mcp"]?[ServerName]);
        var nested = PointsToServer(root?["mcp"]?["servers"]?[ServerName]);
        var detail = format == OpenCodeFormat.V2 ? "format 2.x" : "format 1.x";
        return new(McpClientKind.OpenCode, direct || nested, path, Warning: direct && nested ? OpenCodeDuplicateWarning : null, Detail: detail);
    }

    /// <summary>2.x when "mcp" holds an object "servers", otherwise 1.x (also for a missing file).</summary>
    public static OpenCodeFormat OpenCodeFormatOf(JsonNode? root) =>
        root?["mcp"]?["servers"] is JsonObject ? OpenCodeFormat.V2 : OpenCodeFormat.V1;

    /// <summary>Format of the OpenCode config on disk; 1.x when the file is missing or not valid JSON.</summary>
    public OpenCodeFormat DetectOpenCodeFormat(string? path = null)
    {
        var file = path ?? Locations.OpenCodeConfig;
        try
        {
            return File.Exists(file) ? OpenCodeFormatOf(JsoncEditor.Parse(File.ReadAllText(file))) : OpenCodeFormat.V1;
        }
        catch (Exception ex) when (ex is ClientConfigException or IOException or InvalidOperationException)
        {
            return OpenCodeFormat.V1;
        }
    }

    public static IReadOnlyList<string> OpenCodeEntryPath(OpenCodeFormat format) =>
        format == OpenCodeFormat.V2 ? ["mcp", "servers", ServerName] : ["mcp", ServerName];

    public JsonObject ClaudeDesktopEntry() => new() { ["command"] = ServerExe, ["args"] = new JsonArray("--stdio") };

    public JsonObject OpenCodeEntry() => new() { ["type"] = "local", ["command"] = new JsonArray(ServerExe, "--stdio"), ["enabled"] = true };

    public JsonObject VsCodeEntry() => new() { ["type"] = "stdio", ["command"] = ServerExe, ["args"] = new JsonArray("--stdio") };

    public JsonObject CopilotCliEntry() => new()
    {
        ["type"] = "local",
        ["command"] = ServerExe,
        ["args"] = new JsonArray("--stdio"),
        ["tools"] = new JsonArray("*"),
    };

    public JsonObject OpenCodeWslEntry() => new() { ["type"] = "local", ["command"] = new JsonArray(OpenCodeWslExePath, "--stdio"), ["enabled"] = true };

    /// <summary>The entry as it is shown and copied: <c>"polarion": { … }</c>.</summary>
    public static string EntryText(JsonObject entry) => $"\"{ServerName}\": {entry.ToJsonString()}";

    public WriteResult WriteClaudeDesktop() => WriteEntry(Locations.ClaudeDesktopConfig, ["mcpServers", ServerName], ClaudeDesktopEntry());

    /// <summary>Writes into the level of the format the existing file uses; other servers stay where they are.</summary>
    public WriteResult WriteOpenCode(string? path = null)
    {
        var file = path ?? Locations.OpenCodeConfig;
        return WriteEntry(file, OpenCodeEntryPath(DetectOpenCodeFormat(file)), OpenCodeEntry());
    }

    public WriteResult WriteCopilotCli() => WriteEntry(Locations.CopilotCliConfig, ["mcpServers", ServerName], CopilotCliEntry());

    public WriteResult WriteVsCode(string? workspaceFolder = null) =>
        WriteEntry(workspaceFolder is null ? Locations.VsCodeUserConfig : VsCodeWorkspaceConfig(workspaceFolder), ["servers", ServerName], VsCodeEntry());

    /// <summary>
    /// Prompt to paste into an AI assistant that sets up the server itself. Built from the same entry the
    /// one-click write uses; contains no token, Polarion URL or project name.
    /// </summary>
    public string Prompt(McpClientKind kind) => kind switch
    {
        McpClientKind.ClaudeCode =>
            $"Set up the MCP server “{ServerName}” for me: run {ClaudeCodeCommand}. If the entry already exists, " +
            $"remove it first with claude mcp remove --scope user {ServerName}. Then check with claude mcp list that “{ServerName}” is connected. " +
            "Do not add any tokens – Polarion MCP Manager manages them.",
        McpClientKind.ClaudeDesktop =>
            $"Edit the file {Locations.ClaudeDesktopConfig}: under “mcpServers”, add or replace the entry {EntryText(ClaudeDesktopEntry())}. " +
            FileRules + " Then quit and restart Claude Desktop.",
        McpClientKind.OpenCode => OpenCodePrompt(Locations.OpenCodeConfig, OpenCodeEntry()),
        McpClientKind.OpenCodeWsl => OpenCodePrompt(OpenCodeWslConfig + " in WSL", OpenCodeWslEntry()),
        McpClientKind.CopilotCli =>
            $"Set up the MCP server “{ServerName}” for me: run {CopilotCliCommand}. If an entry with this name already exists in " +
            $"~/.copilot/mcp-config.json, replace it. Then check with copilot mcp list that “{ServerName}” is listed. " +
            "Do not add any tokens or headers – Polarion MCP Manager manages them.",
        _ =>
            $"Edit my VS Code user file {Locations.VsCodeUserConfig}: under “servers”, add or replace the entry {EntryText(VsCodeEntry())}. " +
            FileRules + $" Then open “MCP: List Servers” in VS Code and start “{ServerName}”.",
    };

    private static string OpenCodePrompt(string file, JsonObject entry) =>
        $"First run opencode --version. Then edit the file {file} (or opencode.jsonc next to it if that exists): with OpenCode 1.x the entry " +
        "belongs directly under “mcp”, with OpenCode 2.x under “mcp” → “servers”. " +
        $"Add or replace the entry {EntryText(entry)} there. Do not move other servers between the two levels. " +
        FileRules + " Then restart OpenCode.";

    /// <summary>Who the prompt is for.</summary>
    public static string PromptTarget(McpClientKind kind) => kind switch
    {
        McpClientKind.ClaudeCode => "Paste into Claude Code",
        McpClientKind.ClaudeDesktop => "for an assistant with file access (e.g. Claude Code)",
        McpClientKind.OpenCode or McpClientKind.OpenCodeWsl => "Paste into OpenCode",
        McpClientKind.CopilotCli => "Paste into Copilot CLI",
        _ => "Paste into Copilot Chat in agent mode",
    };

    /// <summary>Question to check the setup after restarting the client (design D7).</summary>
    public static string TestQuestion(string? project) => project is null
        ? "Test question after the restart: “Which Polarion projects do you know?”"
        : $"Test question after the restart: “Which Polarion projects do you know?” or “Show the requirement IDs in {project}”";

    /// <summary>Adds or replaces the entry; backs up an existing file; refuses invalid JSON.</summary>
    /// <exception cref="ClientConfigException">The file is not valid JSON; nothing changed.</exception>
    public WriteResult WriteEntry(string path, IReadOnlyList<string> entryPath, JsonNode entry)
    {
        var exists = File.Exists(path);
        var original = exists ? File.ReadAllText(path) : "";
        var updated = JsoncEditor.SetProperty(original, entryPath, entry);

        string? backup = null;
        if (exists)
        {
            backup = $"{path}.polarion-mcp-backup-{_time.GetLocalNow():yyyyMMddHHmmss}";
            File.Copy(path, backup, overwrite: true);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".polarion-mcp-tmp";
        File.WriteAllText(tmp, updated);
        File.Move(tmp, path, overwrite: true);
        return new WriteResult(path, backup);
    }

    /// <summary>Finds the claude CLI on PATH (claude.exe, .cmd or .bat).</summary>
    public static string? FindClaudeCli(string? pathVariable = null) => FindCli("claude", pathVariable);

    /// <summary>Finds the GitHub Copilot CLI on PATH (copilot.exe, .cmd or .bat).</summary>
    public static string? FindCopilotCli(string? pathVariable = null) => FindCli("copilot", pathVariable);

    private static string? FindCli(string command, string? pathVariable)
    {
        var path = pathVariable ?? Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in new[] { command + ".exe", command + ".cmd", command + ".bat" })
            {
                var candidate = Path.Join(dir.Trim('"'), name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    /// <summary>Runs "claude mcp add …". Returns success and the CLI's output.</summary>
    public async Task<(bool Ok, string Output)> RunClaudeCodeAsync(CancellationToken ct = default)
    {
        var cli = FindClaudeCli();
        if (cli is null)
        {
            return (false, ClaudeCliMissing);
        }

        var psi = new ProcessStartInfo(cli)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in new[] { "mcp", "add", "--scope", "user", ServerName, "--", ServerExe, "--stdio" })
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("claude could not be started.");
        var stdout = p.StandardOutput.ReadToEndAsync(ct);
        var stderr = p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct).ConfigureAwait(false);
        var output = ((await stdout.ConfigureAwait(false)) + (await stderr.ConfigureAwait(false))).Trim();
        return (p.ExitCode == 0, output);
    }
}
