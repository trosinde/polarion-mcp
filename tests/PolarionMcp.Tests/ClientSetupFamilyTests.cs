using System.Text.Json.Nodes;
using PolarionMcp.Manager.Core.Ipc;
using PolarionMcp.Manager.Core.Services;
using PolarionMcp.Manager.Core.ViewModels;

namespace PolarionMcp.Tests;

// spec: client-setup, manager-app ("MCP clients page", "CLI and Desktop toggle", "Content of a side");
// taken over from AzDO MCP (change unify-client-setup).
public sealed class ClientSetupFamilyTests : IAsyncDisposable
{
    private const string Exe = @"C:\Users\max.muster\AppData\Local\PolarionMcp\current\polarion-mcp.exe";

    private static readonly McpClientKind[] All =
        [McpClientKind.ClaudeCode, McpClientKind.ClaudeDesktop, McpClientKind.CopilotCli, McpClientKind.VsCode, McpClientKind.OpenCode, McpClientKind.OpenCodeWsl];

    private readonly Harness _h = new();
    private readonly ManagerHost _host = new(new InMemoryPipeHub());
    private readonly RecordingShell _shell = new();
    private readonly ClientSetupService _setup;
    private readonly ManagerContext _ctx;

    public ClientSetupFamilyTests()
    {
        var profile = Path.Join(_h.Root, "profile");
        _setup = new ClientSetupService(Exe, new ClientLocations(profile, Path.Join(profile, "AppData", "Roaming"), @"C:\Users\max.muster\AppData\Local"));
        _ctx = new ManagerContext(_h.Paths, _h.Store, _h.Clients, _host, _setup, new MemoryAutostart(), _shell);
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        _h.Dispose();
    }

    private static void WriteFile(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    // ---- client files ----

    [Fact] // Scenarios: Existing servers kept; Backup created
    public void Claude_desktop_keeps_other_servers_and_backs_up()
    {
        var file = _setup.Locations.ClaudeDesktopConfig;
        WriteFile(file, """{ "mcpServers": { "other": { "command": "other.exe" } }, "theme": "dark" }""");
        Assert.False(_setup.Detect(McpClientKind.ClaudeDesktop).IsConfigured);

        var r = _setup.WriteClaudeDesktop();

        var json = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal("other.exe", json["mcpServers"]!["other"]!["command"]!.GetValue<string>());
        Assert.Equal(Exe, json["mcpServers"]!["polarion"]!["command"]!.GetValue<string>());
        Assert.Equal("--stdio", json["mcpServers"]!["polarion"]!["args"]![0]!.GetValue<string>());
        Assert.Equal("dark", json["theme"]!.GetValue<string>());
        Assert.NotNull(r.BackupPath);
        Assert.Contains(".polarion-mcp-backup-", r.BackupPath, StringComparison.Ordinal);
        Assert.DoesNotContain("polarion-mcp", File.ReadAllText(r.BackupPath!), StringComparison.Ordinal);
        Assert.True(_setup.Detect(McpClientKind.ClaudeDesktop).IsConfigured);
    }

    [Fact]
    public void Writing_twice_replaces_the_entry()
    {
        _setup.WriteClaudeDesktop();
        _setup.WriteClaudeDesktop();
        var json = JsonNode.Parse(File.ReadAllText(_setup.Locations.ClaudeDesktopConfig))!;
        Assert.Single(json["mcpServers"]!.AsObject());
    }

    [Fact] // Scenario: Broken file
    public void Invalid_file_is_not_written()
    {
        var file = _setup.Locations.ClaudeDesktopConfig;
        WriteFile(file, "{ \"mcpServers\": ");
        var ex = Assert.Throws<ClientConfigException>(() => _setup.WriteClaudeDesktop());
        Assert.Contains("not valid JSON", ex.Message, StringComparison.Ordinal);
        Assert.Equal("{ \"mcpServers\": ", File.ReadAllText(file));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(file)!, "*backup*"));
        Assert.NotNull(_setup.Detect(McpClientKind.ClaudeDesktop).Problem);
    }

    [Fact] // Scenario: JSONC comments kept
    public void Opencode_jsonc_comments_are_kept()
    {
        var file = _setup.Locations.OpenCodeConfig;
        WriteFile(file, """
            {
              // my comment
              "$schema": "https://opencode.ai/config.json",
              /* block comment */
              "mcp": {
                "other": { "type": "local", "command": ["x"] } // inline
              }
            }
            """);
        _setup.WriteOpenCode();
        var text = File.ReadAllText(file);
        Assert.Contains("// my comment", text, StringComparison.Ordinal);
        Assert.Contains("/* block comment */", text, StringComparison.Ordinal);
        Assert.Contains("// inline", text, StringComparison.Ordinal);
        var json = JsoncEditor.Parse(text)!;
        Assert.Equal("local", json["mcp"]!["polarion"]!["type"]!.GetValue<string>());
        Assert.Equal(Exe, json["mcp"]!["polarion"]!["command"]![0]!.GetValue<string>());
        Assert.NotNull(json["mcp"]!["other"]);
        Assert.True(_setup.Detect(McpClientKind.OpenCode).IsConfigured);
    }

    [Fact]
    public void Vscode_user_and_workspace()
    {
        _setup.WriteVsCode();
        Assert.Equal("stdio", JsonNode.Parse(File.ReadAllText(_setup.Locations.VsCodeUserConfig))!["servers"]!["polarion"]!["type"]!.GetValue<string>());
        Assert.True(_setup.Detect(McpClientKind.VsCode).IsConfigured);

        var ws = Path.Join(_h.Root, "ws");
        Directory.CreateDirectory(ws);
        var r = _setup.WriteVsCode(ws);
        Assert.Equal(Path.Join(ws, ".vscode", "mcp.json"), r.Path);
        Assert.Null(r.BackupPath);
    }

    [Fact] // Scenario: Written configuration
    public void No_token_or_url_in_client_files()
    {
        _h.AddConnection("POLARION", "PROJ-X");
        _setup.WriteClaudeDesktop();
        _setup.WriteOpenCode();
        _setup.WriteVsCode();
        _setup.WriteCopilotCli();
        foreach (var f in new[] { _setup.Locations.ClaudeDesktopConfig, _setup.Locations.OpenCodeConfig, _setup.Locations.VsCodeUserConfig, _setup.Locations.CopilotCliConfig })
        {
            var text = File.ReadAllText(f);
            Assert.DoesNotContain(Harness.Token, text, StringComparison.Ordinal);
            Assert.DoesNotContain("http", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Empty_file_gets_the_entry()
    {
        var text = JsoncEditor.SetProperty("", ["mcpServers", "polarion"], new JsonObject { ["command"] = "x" });
        Assert.Equal("x", JsonNode.Parse(text)!["mcpServers"]!["polarion"]!["command"]!.GetValue<string>());
    }

    // ---- Claude Code ----

    [Fact] // Scenario: CLI missing
    public void Claude_code_command_and_cli_detection()
    {
        Assert.Equal($"claude mcp add --scope user polarion -- \"{Exe}\" --stdio", _setup.ClaudeCodeCommand);
        var dir = Path.Join(_h.Root, "bin");
        Directory.CreateDirectory(dir);
        Assert.Null(ClientSetupService.FindClaudeCli(dir));
        File.WriteAllText(Path.Join(dir, "claude.cmd"), "");
        Assert.Equal(Path.Join(dir, "claude.cmd"), ClientSetupService.FindClaudeCli(dir));
        Assert.Equal("Claude Code CLI (“claude”) not found. Copy the command and run it in a terminal.", ClientSetupService.ClaudeCliMissing);
    }

    [Fact]
    public void Claude_code_detected_from_user_config()
    {
        WriteFile(_setup.Locations.ClaudeCodeConfig,
            new JsonObject { ["mcpServers"] = new JsonObject { ["polarion"] = new JsonObject { ["type"] = "stdio", ["command"] = Exe, ["args"] = new JsonArray("--stdio") } } }.ToJsonString());
        Assert.True(_setup.Detect(McpClientKind.ClaudeCode).IsConfigured);
    }

    // ---- Copilot CLI ----

    [Fact] // Scenarios: Copilot CLI detected; Write without the CLI
    public void Copilot_cli_entry_is_written_and_detected()
    {
        var file = _setup.Locations.CopilotCliConfig;
        Assert.Equal(Path.Join(_h.Root, "profile", ".copilot", "mcp-config.json"), file);
        Assert.False(_setup.Detect(McpClientKind.CopilotCli).IsConfigured);

        WriteFile(file, """{ "mcpServers": { "other": { "type": "local", "command": "other.exe" } } }""");
        var r = _setup.WriteCopilotCli();

        var json = JsonNode.Parse(File.ReadAllText(file))!;
        var entry = json["mcpServers"]!["polarion"]!;
        Assert.Equal("local", entry["type"]!.GetValue<string>());
        Assert.Equal(Exe, entry["command"]!.GetValue<string>());
        Assert.Equal("--stdio", entry["args"]![0]!.GetValue<string>());
        Assert.Equal("*", entry["tools"]![0]!.GetValue<string>());
        Assert.Equal("other.exe", json["mcpServers"]!["other"]!["command"]!.GetValue<string>());
        Assert.NotNull(r.BackupPath);
        Assert.True(_setup.Detect(McpClientKind.CopilotCli).IsConfigured);
    }

    [Fact]
    public void Copilot_cli_command_and_cli_detection()
    {
        Assert.Equal($"copilot mcp add polarion -- \"{Exe}\" --stdio", _setup.CopilotCliCommand);
        var dir = Path.Join(_h.Root, "bin");
        Directory.CreateDirectory(dir);
        Assert.Null(ClientSetupService.FindCopilotCli(dir));
        File.WriteAllText(Path.Join(dir, "copilot.cmd"), "");
        Assert.Equal(Path.Join(dir, "copilot.cmd"), ClientSetupService.FindCopilotCli(dir));
    }

    // ---- OpenCode ----

    [Fact] // Scenario: New file
    public void Opencode_new_file_gets_format_1x()
    {
        Assert.Equal(OpenCodeFormat.V1, _setup.DetectOpenCodeFormat());
        _setup.WriteOpenCode();
        var json = JsoncEditor.Parse(File.ReadAllText(_setup.Locations.OpenCodeConfig))!;
        Assert.NotNull(json["mcp"]!["polarion"]);
        Assert.Null(json["mcp"]!["servers"]);
        var state = _setup.Detect(McpClientKind.OpenCode);
        Assert.True(state.IsConfigured);
        Assert.Equal("format 1.x", state.Detail);
        var card = new ClientsViewModel(_ctx).Tools[2].Cli;
        Assert.Equal(("set up · format 1.x", "Green"), (card.Status.Text, card.Status.Color));
    }

    [Fact] // Scenario: 2.x file
    public void Opencode_2x_file_gets_entry_under_servers_and_keeps_others()
    {
        WriteFile(_setup.Locations.OpenCodeConfig, """
            {
              // comment stays
              "mcp": {
                "servers": {
                  "other": { "type": "local", "command": ["other"] }
                }
              }
            }
            """);
        Assert.Equal(OpenCodeFormat.V2, _setup.DetectOpenCodeFormat());

        _setup.WriteOpenCode();
        var text = File.ReadAllText(_setup.Locations.OpenCodeConfig);
        Assert.Contains("// comment stays", text, StringComparison.Ordinal);
        var json = JsoncEditor.Parse(text)!;
        Assert.Equal(Exe, json["mcp"]!["servers"]!["polarion"]!["command"]![0]!.GetValue<string>());
        Assert.NotNull(json["mcp"]!["servers"]!["other"]);
        Assert.Null(json["mcp"]!["polarion"]);
        var state = _setup.Detect(McpClientKind.OpenCode);
        Assert.True(state.IsConfigured);
        Assert.Null(state.Warning);
        Assert.Equal("format 2.x", state.Detail);
    }

    [Fact] // Scenario: Entry on both levels
    public void Opencode_entry_on_both_levels_is_flagged()
    {
        WriteFile(_setup.Locations.OpenCodeConfig, """
            { "mcp": { "polarion": { "type": "local", "command": ["polarion-mcp.exe", "--stdio"] }, "servers": { "polarion": { "type": "local", "command": ["polarion-mcp.exe", "--stdio"] } } } }
            """);
        Assert.Equal(ClientSetupService.OpenCodeDuplicateWarning, _setup.Detect(McpClientKind.OpenCode).Warning);
        var card = new ClientsViewModel(_ctx).Tools[2].Cli;
        Assert.Equal(("check", "Yellow"), (card.Status.Text, card.Status.Color));
        Assert.Equal("“polarion” is under “mcp” and under “mcp” → “servers” – keep one", card.Warning);
    }

    [Fact] // Scenario: WSL path
    public void Wsl_path_conversion()
    {
        Assert.Equal("/mnt/c/Users/max.muster/AppData/Local/PolarionMcp/current/polarion-mcp.exe", ClientSetupService.WslPath(Exe));
        Assert.Equal("/mnt/d/tools/polarion-mcp.exe", ClientSetupService.WslPath(@"D:\tools\polarion-mcp.exe"));
        Assert.Equal("relative/polarion-mcp.exe", ClientSetupService.WslPath(@"relative\polarion-mcp.exe"));
    }

    [Fact]
    public void Wsl_entry_uses_the_mnt_path()
    {
        var entry = _setup.OpenCodeWslEntry();
        Assert.Equal(_setup.OpenCodeWslExePath, entry["command"]![0]!.GetValue<string>());
        Assert.Equal("--stdio", entry["command"]![1]!.GetValue<string>());
        Assert.True(entry["enabled"]!.GetValue<bool>());
    }

    // ---- prompts ----

    [Fact] // Scenario: Claude Code prompt
    public void Claude_code_prompt_runs_add_and_checks_list()
    {
        var p = _setup.Prompt(McpClientKind.ClaudeCode);
        Assert.Contains(_setup.ClaudeCodeCommand, p, StringComparison.Ordinal);
        Assert.Contains("claude mcp list", p, StringComparison.Ordinal);
        Assert.Equal("Paste into Claude Code", ClientSetupService.PromptTarget(McpClientKind.ClaudeCode));
    }

    [Fact] // Scenario: Copilot CLI prompt
    public void Copilot_cli_prompt_runs_add_and_checks_list()
    {
        var p = _setup.Prompt(McpClientKind.CopilotCli);
        Assert.Contains(_setup.CopilotCliCommand, p, StringComparison.Ordinal);
        Assert.Contains("~/.copilot/mcp-config.json", p, StringComparison.Ordinal);
        Assert.Contains("copilot mcp list", p, StringComparison.Ordinal);
        Assert.Equal("Paste into Copilot CLI", ClientSetupService.PromptTarget(McpClientKind.CopilotCli));
        Assert.Equal("Paste into Copilot Chat in agent mode", ClientSetupService.PromptTarget(McpClientKind.VsCode));
    }

    [Fact] // Scenario: OpenCode prompt checks the version
    public void Opencode_prompt_checks_version_and_keeps_both_formats()
    {
        var p = _setup.Prompt(McpClientKind.OpenCode);
        Assert.StartsWith("First run opencode --version.", p, StringComparison.Ordinal);
        Assert.Contains(_setup.Locations.OpenCodeConfig, p, StringComparison.Ordinal);
        Assert.Contains("\"polarion\": " + _setup.OpenCodeEntry().ToJsonString(), p, StringComparison.Ordinal);
        Assert.Contains("with OpenCode 2.x under “mcp” → “servers”", p, StringComparison.Ordinal);
        Assert.Contains("Do not move other servers between the two levels.", p, StringComparison.Ordinal);
        Assert.Contains("backup copy", p, StringComparison.Ordinal);
    }

    [Fact]
    public void Opencode_wsl_prompt_uses_the_mnt_path()
    {
        var p = _setup.Prompt(McpClientKind.OpenCodeWsl);
        Assert.Contains("~/.config/opencode/opencode.json in WSL", p, StringComparison.Ordinal);
        Assert.Contains(_setup.OpenCodeWslExePath, p, StringComparison.Ordinal);
        Assert.Contains("opencode --version", p, StringComparison.Ordinal);
    }

    [Fact] // Scenario: Claude Desktop prompt for an assistant with file access
    public void Desktop_prompt_is_for_an_assistant_with_file_access()
    {
        Assert.Equal("for an assistant with file access (e.g. Claude Code)", ClientSetupService.PromptTarget(McpClientKind.ClaudeDesktop));
        var p = _setup.Prompt(McpClientKind.ClaudeDesktop);
        Assert.Contains("claude_desktop_config.json", p, StringComparison.Ordinal);
        Assert.Contains("“mcpServers”", p, StringComparison.Ordinal);
    }

    [Fact]
    public void Vscode_prompt_uses_the_user_mcp_json()
    {
        var p = _setup.Prompt(McpClientKind.VsCode);
        Assert.Contains(_setup.Locations.VsCodeUserConfig, p, StringComparison.Ordinal);
        Assert.Contains("\"type\":\"stdio\"", p, StringComparison.Ordinal);
    }

    [Fact] // Scenario: No secrets in prompts
    public void Prompts_contain_no_token_url_or_project_name()
    {
        _h.AddConnection("POLARION", "PROJ-X");
        var vm = new ClientsViewModel(_ctx);
        foreach (var prompt in All.Select(_setup.Prompt))
        {
            Assert.Contains("polarion", prompt, StringComparison.Ordinal);
            Assert.DoesNotContain(Harness.Token, prompt, StringComparison.Ordinal);
            Assert.DoesNotContain("polarion.example.local", prompt, StringComparison.Ordinal);
            Assert.DoesNotContain("PROJ-X", prompt, StringComparison.Ordinal);
            Assert.Contains("tokens", prompt, StringComparison.Ordinal);
        }

        Assert.All(vm.Cards, c => Assert.DoesNotContain("PROJ-X", c.Prompt, StringComparison.Ordinal));
    }

    [Fact] // Scenarios: Test question with project; No project yet
    public void Test_question_with_and_without_a_project()
    {
        var vm = new ClientsViewModel(_ctx);
        Assert.Equal("Test question after the restart: “Which Polarion projects do you know?”", vm.Cards[0].TestQuestion);

        _h.AddConnection("POLARION", "PROJ-X", "PROJ-Y");
        _h.EditProject("POLARION", "PROJ-X", p => p.Visible = false);
        vm.Refresh();
        Assert.Contains("“Show the requirement IDs in PROJ-Y”", vm.Cards[0].TestQuestion, StringComparison.Ordinal);
    }

    // ---- page ----

    [Fact] // Scenario: Toggle side
    public void Page_has_three_tools_with_cli_first()
    {
        var vm = new ClientsViewModel(_ctx);
        Assert.Equal(
            [("Claude Code", "Claude Desktop"), ("Copilot CLI", "VS Code"), ("OpenCode", "OpenCode Desktop")],
            vm.Tools.Select(t => (t.Cli.Name, t.Desktop.Name)));
        Assert.Equal(["Claude", "GitHub Copilot", "OpenCode"], vm.Tools.Select(t => t.Name));
        Assert.Equal(["Claude Code", "Claude Desktop", "Copilot CLI", "VS Code", "OpenCode"], vm.Cards.Select(c => c.Name));
        Assert.All(vm.Tools, t => Assert.Same(t.Cli, t.Active));
        Assert.All(vm.Tools, t => Assert.Equal(("CLI", "Desktop"), (t.Cli.Badge, t.Desktop.Badge)));
        Assert.All(vm.Cards, c => Assert.Equal("not set up", c.Status.Text));

        var claude = vm.Tools[0];
        claude.ShowDesktopCommand.Execute(null);
        Assert.True(claude.IsDesktop);
        Assert.Same(claude.Desktop, claude.Active);
        claude.ShowCliCommand.Execute(null);
        Assert.Same(claude.Cli, claude.Active);
    }

    [Fact] // Scenarios: Unfold prompt; Copy prompt
    public void Page_prompt_is_folded_and_copy_works_folded()
    {
        var vm = new ClientsViewModel(_ctx);
        var copilot = vm.Tools[1].Cli;
        Assert.False(copilot.IsPromptOpen);
        Assert.Equal("Show prompt", copilot.PromptToggleText);

        copilot.CopyPromptCommand!.Execute(null);
        Assert.Equal(_setup.Prompt(McpClientKind.CopilotCli), _shell.Copied.Single());

        copilot.TogglePromptCommand.Execute(null);
        Assert.True(copilot.IsPromptOpen);
        Assert.Equal("Hide prompt", copilot.PromptToggleText);
    }

    [Fact] // Scenario: WSL path
    public void Page_opencode_wsl_switch()
    {
        var vm = new ClientsViewModel(_ctx);
        var openCode = vm.Tools[2].Cli;
        Assert.True(openCode.HasPlatformSwitch);
        Assert.True(openCode.IsWindows);
        Assert.Contains(Exe.Replace("\\", "\\\\", StringComparison.Ordinal), openCode.Snippet, StringComparison.Ordinal);

        openCode.ShowWslCommand!.Execute(null);
        Assert.True(openCode.IsWsl);
        Assert.Contains(_setup.OpenCodeWslExePath, openCode.Snippet, StringComparison.Ordinal);
        Assert.Equal(_setup.Prompt(McpClientKind.OpenCodeWsl), openCode.Prompt);
        Assert.Equal(["Copy JSON"], openCode.Actions.Select(a => a.Text));
        Assert.Equal("copy to set up", openCode.Status.Text);

        openCode.CopyPromptCommand!.Execute(null);
        Assert.Equal(_setup.Prompt(McpClientKind.OpenCodeWsl), _shell.Copied.Single());

        openCode.ShowWindowsCommand!.Execute(null);
        Assert.Equal("not set up", openCode.Status.Text);
    }

    [Fact] // Scenario: Desktop mirrors the CLI status
    public void Page_opencode_desktop_has_no_prompt_and_mirrors_status()
    {
        var vm = new ClientsViewModel(_ctx);
        var desktop = vm.Tools[2].Desktop;
        Assert.True(desktop.IsInfoOnly);
        Assert.False(desktop.HasPrompt);
        Assert.Null(desktop.Snippet);
        Assert.Equal(ClientsViewModel.OpenCodeDesktopText, desktop.Location);
        Assert.DoesNotContain(desktop, vm.Cards);
        Assert.Equal(("uses OpenCode config", "Grey"), (desktop.Status.Text, desktop.Status.Color));

        _setup.WriteOpenCode();
        vm.Refresh();
        Assert.Equal(("uses OpenCode config", "Green"), (desktop.Status.Text, desktop.Status.Color));
    }

    [Fact] // Scenarios: Path shown; Portable version
    public void Page_shows_the_path_and_the_note()
    {
        var vm = new ClientsViewModel(_ctx);
        Assert.Equal(@"%LOCALAPPDATA%\PolarionMcp\current\polarion-mcp.exe", vm.ExeDisplayPath);
        Assert.Equal(ClientsViewModel.PathNote, vm.PathNoteText);
        vm.CopyPathCommand.Execute(null);
        Assert.Equal(Exe, _shell.Copied.Single());

        var portable = new ClientSetupService(Exe, _setup.Locations) { IsInstalled = false };
        var ctx = new ManagerContext(_h.Paths, _h.Store, _h.Clients, _host, portable, new MemoryAutostart(), _shell);
        Assert.Equal(ClientsViewModel.PortablePathNote, new ClientsViewModel(ctx).PathNoteText);
    }

    [Fact]
    public void Page_shows_client_files_with_placeholders_for_the_user_folders()
    {
        var vm = new ClientsViewModel(_ctx);
        Assert.StartsWith(@"%USERPROFILE%" + Path.DirectorySeparatorChar + ".copilot", vm.Tools[1].Cli.Location, StringComparison.Ordinal);
        Assert.StartsWith(@"%APPDATA%" + Path.DirectorySeparatorChar + "Claude", vm.Tools[0].Desktop.Location, StringComparison.Ordinal);
        Assert.DoesNotContain(_h.Root, string.Concat(vm.Cards.Select(c => c.Location)), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Page_workspace_write_asks_for_a_folder()
    {
        var vm = new ClientsViewModel(_ctx);
        var workspace = vm.Tools[1].Desktop.Actions.Single(a => a.Text == "Workspace .vscode/mcp.json …");
        workspace.Command.Execute(null);
        Assert.Empty(_shell.Infos);

        _shell.Folder = Path.Join(_h.Root, "ws");
        workspace.Command.Execute(null);
        Assert.True(File.Exists(Path.Join(_h.Root, "ws", ".vscode", "mcp.json")));
        Assert.Single(_shell.Infos);
    }
}
