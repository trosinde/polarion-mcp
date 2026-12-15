using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Ipc;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Manager.Core.Ipc;
using PolarionMcp.Manager.Core.Services;
using PolarionMcp.Manager.Core.ViewModels;

namespace PolarionMcp.Tests;

/// <summary>View models of the Manager against the fake Polarion and the in-memory pipe.</summary>
// spec: manager-app, client-setup, approval-flow
public sealed class ManagerViewModelTests : IAsyncDisposable
{
    private readonly Harness _h = new();
    private readonly InMemoryPipeHub _hub = new();
    private readonly ManagerHost _host;
    private readonly RecordingShell _shell = new();
    private readonly MemoryAutostart _autostart = new();
    private readonly ManagerContext _ctx;

    public ManagerViewModelTests()
    {
        _host = new ManagerHost(_hub);
        _host.Start();
        var clientDir = Path.Combine(_h.Root, "clients");
        var setup = new ClientSetupService(@"C:\Users\max.muster\AppData\Local\PolarionMcp\polarion-mcp.exe",
            new ClientLocations(clientDir, Path.Join(clientDir, "Roaming"), Path.Join(clientDir, "Local")));
        _ctx = new ManagerContext(_h.Paths, _h.Store, _h.Clients, _host, setup, _autostart, _shell);
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        _h.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact] // Scenario: Add with a wrong token
    public async Task Connection_with_wrong_token_is_not_saved()
    {
        var vm = new ConnectionsViewModel(_ctx);
        vm.Load();
        Assert.True(vm.IsNew);
        vm.Url = Harness.Url;
        vm.Token = "wrong-token-value";
        await vm.SaveCommand.ExecuteAsync();
        Assert.True(vm.Failed);
        Assert.Contains("401 Token expired or invalid", vm.Message);
        Assert.Empty(_h.Store.Connections);
    }

    [Fact] // Scenarios: Stored token; same test as the command line
    public async Task Connection_is_tested_saved_and_token_never_shown()
    {
        var vm = new ConnectionsViewModel(_ctx);
        vm.Load();
        var cleared = 0;
        vm.TokenCleared += (_, _) => cleared++;
        vm.Url = Harness.Url;
        vm.Token = Harness.Token;
        await vm.SaveCommand.ExecuteAsync();

        Assert.False(vm.Failed, vm.Message);
        Assert.Contains("Saved POLARION.", vm.Message);
        Assert.Equal("POLARION", Assert.Single(vm.Items).ShortName);
        Assert.False(vm.IsNew);
        Assert.Equal("", vm.Token);
        Assert.True(cleared > 0);
        Assert.Contains(vm.Report, l => l.Contains("REST API v1"));
        Assert.DoesNotContain(Harness.Token, string.Join("\n", vm.Report) + vm.Message);
        Assert.Equal("Personal access token (stored encrypted, cannot be shown again)", ConnectionsViewModel.TokenLabel);

        await vm.TestCommand.ExecuteAsync();
        Assert.Equal("Connection test passed.", vm.Message.Split(Environment.NewLine)[0]);
    }

    [Fact] // Scenario: Restricted token in the Manager
    public async Task Connection_with_restricted_token_names_its_projects()
    {
        _h.Polarion.Override("/rest/v1/projects?", System.Net.HttpStatusCode.Forbidden, """{"errors":[{"status":"403","detail":"Forbidden"}]}""");
        _h.Polarion.Add("XPR_FW", "XPR-1", "sysReq", "Stop");
        var vm = new ConnectionsViewModel(_ctx);
        vm.Load();
        vm.Url = Harness.Url;
        vm.Token = Harness.Token;
        Assert.False(vm.AddProjectCommand.CanExecute(null));
        await vm.SaveCommand.ExecuteAsync();
        Assert.True(vm.Failed);
        Assert.StartsWith("403 The token may not list projects", vm.Message, StringComparison.Ordinal);

        vm.Token = Harness.Token;
        vm.Project = Harness.Url + "/#/project/XPR_FW/home";
        await vm.SaveCommand.ExecuteAsync();
        Assert.False(vm.Failed, vm.Message);
        Assert.Equal("", vm.Project);

        vm.Project = "LAB";
        Assert.True(vm.AddProjectCommand.CanExecute(null));
        await vm.AddProjectCommand.ExecuteAsync();
        Assert.False(vm.Failed, vm.Message);
        Assert.Contains("Project LAB added to POLARION.", vm.Message);
        Assert.Equal(["XPR_FW", "LAB"], _h.Store.Find("POLARION")!.Projects.Select(p => p.Id));

        vm.Project = "NOPE";
        await vm.AddProjectCommand.ExecuteAsync();
        Assert.True(vm.Failed);
        Assert.Contains("Project “NOPE” is not readable with this token", vm.Message);
    }

    [Fact]
    public void Connection_is_removed_only_after_confirmation()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var vm = new ConnectionsViewModel(_ctx);
        vm.Load();
        Assert.Equal("POLARION", vm.Selected!.ShortName);

        _shell.ConfirmAnswer = false;
        vm.RemoveCommand.Execute(null);
        Assert.Single(_h.Store.Connections);

        _shell.ConfirmAnswer = true;
        vm.RemoveCommand.Execute(null);
        Assert.Empty(_h.Store.Connections);
        Assert.True(vm.IsNew);
        Assert.Equal("Removed POLARION.", vm.Message);
    }

    [Fact] // Scenario: Hide a project
    public void Project_visibility_and_requirement_types_are_saved()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        _h.EditProject("POLARION", "XPR_FW", p =>
        {
            p.WorkItemTypes = [new("requirement", "Requirement"), new("task", "Task"), new("testcase", "Test Case")];
            p.RequirementTypes = ["requirement"];
            p.RequirementTypesSource = MappingSource.Auto;
        });
        var vm = new ProjectsViewModel(_ctx);
        vm.Load();
        Assert.Equal(["POLARION/XPR_FW", "POLARION/LAB"], vm.Items.Select(i => i.Key));

        vm.Items[1].Visible = false;
        Assert.False(_h.Store.Find("POLARION")!.FindProject("LAB")!.Visible);

        vm.Selected = vm.Items[0];
        Assert.Equal("automatic", vm.Source);
        vm.Types.Single(t => t.Id == "task").IsRequirement = true;
        vm.SaveTypesCommand.Execute(null);
        var p = _h.Store.Find("POLARION")!.FindProject("XPR_FW")!;
        Assert.Equal(["requirement", "task"], p.RequirementTypes);
        Assert.Equal(MappingSource.Manual, p.RequirementTypesSource);
        Assert.Equal("manual", vm.Source);

        vm.AutoTypesCommand.Execute(null);
        p = _h.Store.Find("POLARION")!.FindProject("XPR_FW")!;
        Assert.Equal(MappingSource.Auto, p.RequirementTypesSource);
        Assert.Equal(["requirement"], p.RequirementTypes);
    }

    [Fact] // Scenario: Hide a project (running servers refuse it without a restart)
    public async Task Hidden_project_is_refused_by_the_executor()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var executor = _h.Executor();
        var vm = new ProjectsViewModel(_ctx);
        vm.Load();
        vm.Items[0].Visible = false;

        var r = await executor.ExecuteAsync("polarion_list_requirement_ids", Args.Of(("project", "XPR_FW")), "Claude Code", Ct);
        Assert.True(r.IsError);
        Assert.Contains("XPR_FW", r.Text);
        Assert.Empty(_h.Polarion.Requests);
    }

    [Fact]
    public async Task Fields_of_a_requirement_type_are_read_on_request()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.EditProject("POLARION", "XPR_FW", p =>
        {
            p.WorkItemTypes = [new("requirement", "Requirement")];
            p.RequirementTypes = ["requirement"];
        });
        var vm = new ProjectsViewModel(_ctx);
        vm.Load();
        Assert.Empty(vm.Fields);
        Assert.Empty(_h.Polarion.Requests);
        Assert.Equal("requirement", vm.FieldType);

        await vm.ReadFieldsCommand.ExecuteAsync();
        Assert.NotEmpty(vm.Fields);
        Assert.Contains(vm.Fields, f => f.Id == "title");
    }

    [Fact] // Scenario: Override and reset
    public void Permission_override_is_saved_and_removed()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var vm = new PermissionsViewModel(_ctx);
        vm.Load();
        Assert.Equal(["Global", "POLARION", "POLARION / XPR_FW"], vm.Scopes.Select(s => s.Text));

        var system = vm.Rows.First(r => r.Name == "polarion_ping");
        Assert.False(system.Editable);
        Assert.Equal("always allowed", system.Note);
        Assert.False(vm.Rows.First(r => r.Name == "polarion_get_history").Editable);

        vm.Scope = vm.Scopes[2];
        var row = vm.Rows.First(r => r.Name == "polarion_get_requirements");
        Assert.True(row.IsInherited);
        Assert.Equal("Allowed", row.Effective);

        row.Selected = row.Options.First(o => o.Mode == PermissionMode.Ask);
        var saved = _h.Permissions.Get();
        Assert.Equal(PermissionMode.Ask, saved.Projects["POLARION/XPR_FW"].Tools["polarion_get_requirements"]);
        row = vm.Rows.First(r => r.Name == "polarion_get_requirements");
        Assert.False(row.IsInherited);
        Assert.Equal("Ask", row.Effective);

        vm.ResetCommand.Execute(row);
        Assert.False(_h.Permissions.Get().Projects.ContainsKey("POLARION/XPR_FW"));
        Assert.True(vm.Rows.First(r => r.Name == "polarion_get_requirements").IsInherited);
    }

    [Fact]
    public void Inherited_mode_comes_from_the_level_above()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var s = new PermissionSettings();
        s.Connections["POLARION"] = new LevelModes { Groups = { [ToolGroup.ReadRequirements] = PermissionMode.Blocked } };
        _h.Permissions.Save(s);
        var vm = new PermissionsViewModel(_ctx);
        vm.Load();
        vm.Scope = vm.Scopes[2];
        var row = vm.Rows.First(r => r.Name == "polarion_get_links");
        Assert.True(row.IsInherited);
        Assert.Equal(PermissionMode.Blocked, row.Inherited);
        Assert.Equal("Blocked", row.Effective);
    }

    [Fact] // The mode switch shows the inherited mode and sets an own value when clicked
    public void Mode_segments_follow_and_set_the_mode()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var vm = new PermissionsViewModel(_ctx);
        vm.Load();
        vm.Scope = vm.Scopes[2];
        var row = vm.Rows.First(r => r.Name == "polarion_get_requirements");
        Assert.True(row.IsInherited);
        Assert.True(row.IsAllowed);
        Assert.False(row.IsAsk);

        row.IsAllowed = false; // a radio button unchecking itself changes nothing
        Assert.True(row.IsInherited);

        row.IsBlocked = true;
        Assert.Equal(PermissionMode.Blocked, _h.Permissions.Get().Projects["POLARION/XPR_FW"].Tools["polarion_get_requirements"]);
        row = vm.Rows.First(r => r.Name == "polarion_get_requirements");
        Assert.False(row.IsInherited);
        Assert.True(row.IsBlocked);
        Assert.False(row.IsAllowed);

        var system = vm.Rows.First(r => r.Name == "polarion_ping");
        system.IsBlocked = true;
        Assert.True(system.IsInherited);
    }

    [Fact]
    public void Effective_mode_matches_the_resolver()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var s = new PermissionSettings { Global = new LevelModes { Groups = { [ToolGroup.ReadStructure] = PermissionMode.Ask } } };
        s.Projects["POLARION/XPR_FW"] = new LevelModes { Tools = { ["polarion_get_links"] = PermissionMode.Blocked } };
        _h.Permissions.Save(s);
        var vm = new PermissionsViewModel(_ctx);
        vm.Load();
        vm.Scope = vm.Scopes[2];
        var connection = _h.Store.Find("POLARION")!;
        foreach (var row in vm.Rows.Where(r => !r.IsGroup && r.Editable))
        {
            var tool = PolarionMcp.Core.Tools.ToolCatalog.Find(row.Name)!;
            var expected = PermissionResolver.Effective(_h.Permissions.Get(), tool.Name, tool.Group, connection, connection.FindProject("XPR_FW"));
            Assert.StartsWith(expected.Mode.ToString(), row.Effective, StringComparison.Ordinal);
        }
    }

    [Fact] // Scenario: Timeout
    public async Task Approval_window_closes_when_the_server_withdraws_the_request()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var s = new PermissionSettings();
        s.Projects["POLARION/XPR_FW"] = new LevelModes { Groups = { [ToolGroup.ReadRequirements] = PermissionMode.Ask } };
        _h.Permissions.Save(s);
        await using var channel = new ManagerChannel(_hub, approvalTimeout: TimeSpan.FromMilliseconds(600), retryInterval: TimeSpan.FromMilliseconds(100));
        channel.Start();
        await Eventually.True(() => channel.IsConnected);
        var vm = new ApprovalsViewModel(_ctx);
        var r = _h.Executor(manager: channel).ExecuteAsync("polarion_list_requirement_ids", Args.Of(("project", "XPR_FW")), "Claude Code", Ct);
        await Eventually.True(() => vm.HasRequest);
        Assert.Equal("No answer – denied", (await r).Text);
        await Eventually.True(() => !vm.HasRequest);
        Assert.Equal("", vm.Countdown);
    }

    [Fact] // Scenario: Filter and export
    public void Log_filters_denied_and_blocked_and_exports_them()
    {
        var now = DateTimeOffset.Now;
        _h.Audit.Append(new AuditRecord { Time = now, Client = "Claude Code", Tool = "polarion_get_requirements", Connection = "POLARION", Project = "XPR_FW", Outcome = AuditOutcome.Ok, Result = "OK", Items = 12 });
        _h.Audit.Append(new AuditRecord { Time = now, Client = "OpenCode", Tool = "polarion_get_requirements", Connection = "POLARION", Project = "XPR_FW", Outcome = AuditOutcome.Denied, Result = "denied" });
        _h.Audit.Append(new AuditRecord { Time = now, Client = "Claude Code", Tool = "polarion_get_links", Connection = "POLARION", Project = "LAB", Outcome = AuditOutcome.Blocked, Result = "Tool blocked" });
        _h.Audit.Append(new AuditRecord { Time = now, Client = "Claude Code", Tool = "polarion_list_fields", Connection = "POLARION", Project = "LAB", Outcome = AuditOutcome.Error, Result = "Server unreachable" });

        var vm = new LogViewModel(_ctx);
        vm.Refresh();
        Assert.Equal(4, vm.Rows.Count);
        Assert.Equal("4 calls · 12 requirements read · avg. 0.0 s", vm.Summary);
        Assert.Equal(["All clients", "Claude Code", "OpenCode"], vm.Clients);

        vm.Result = "Denied / blocked";
        Assert.Equal(2, vm.Rows.Count);
        _shell.SavePath = Path.Combine(_h.Root, "export.csv");
        vm.ExportCommand.Execute(null);
        var csv = File.ReadAllLines(_shell.SavePath);
        Assert.Equal(3, csv.Length);
        Assert.Contains(csv, l => l.EndsWith(";denied", StringComparison.Ordinal));
        Assert.Contains(csv, l => l.EndsWith(";Tool blocked", StringComparison.Ordinal));

        vm.Client = "OpenCode";
        Assert.Single(vm.Rows);

        vm.OpenFolderCommand.Execute(null);
        Assert.Equal(_h.Paths.LogsDirectory, _shell.Opened.Single());
    }

    [Fact] // Scenario: Pause
    public async Task Overview_shows_paused_and_calls_fail()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        await using var channel = new ManagerChannel(_hub, retryInterval: TimeSpan.FromMilliseconds(100));
        channel.Start();
        channel.SetClientName("Claude Code");
        await Eventually.True(() => _host.Instances.Count == 1);

        var main = new MainViewModel(_ctx);
        main.Load();
        Assert.Equal("MCP server running · 1 instance(s)", main.Overview.ServerState);
        await main.Overview.PauseCommand.ExecuteAsync();
        await Eventually.True(() => main.Overview.Paused && channel.IsPaused);
        Assert.Equal("MCP server paused · 1 instance(s)", main.Overview.ServerState);

        var executor = _h.Executor(manager: channel);
        var r = await executor.ExecuteAsync("polarion_list_requirement_ids", Args.Of(("project", "XPR_FW")), "Claude Code", Ct);
        Assert.True(r.IsError);
        Assert.Equal("Paused by the user", r.Text);

        await main.Overview.ResumeCommand.ExecuteAsync();
        await Eventually.True(() => !main.Overview.Paused && !channel.IsPaused);
    }

    [Fact] // Scenario: Two requests
    public async Task Approval_window_shows_one_request_and_counts_the_others()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var s = new PermissionSettings();
        s.Projects["POLARION/XPR_FW"] = new LevelModes { Groups = { [ToolGroup.ReadRequirements] = PermissionMode.Ask } };
        s.Projects["POLARION/XPR_FW"].Groups[ToolGroup.ReadStructure] = PermissionMode.Ask;
        _h.Permissions.Save(s);
        await using var channel = new ManagerChannel(_hub, approvalTimeout: TimeSpan.FromSeconds(60), retryInterval: TimeSpan.FromMilliseconds(100));
        channel.Start();
        await Eventually.True(() => channel.IsConnected);

        var vm = new ApprovalsViewModel(_ctx);
        var shown = new List<bool>();
        vm.VisibilityRequested += (_, v) => shown.Add(v);
        var executor = _h.Executor(manager: channel);
        var first = executor.ExecuteAsync("polarion_list_requirement_ids", Args.Of(("project", "XPR_FW")), "Claude Code", Ct);
        await Eventually.True(() => _host.PendingApprovals.Count == 1);
        var second = executor.ExecuteAsync("polarion_list_fields", Args.Of(("project", "XPR_FW"), ("type", "requirement")), "Claude Code", Ct);
        await Eventually.True(() => _host.PendingApprovals.Count == 2 && vm.Waiting == 1);

        Assert.Equal("polarion_list_requirement_ids", vm.Tool);
        Assert.Equal("POLARION · XPR_FW", vm.Scope);
        Assert.Equal("1 more waiting", vm.WaitingText);
        Assert.StartsWith("Denied automatically in 0:5", vm.Countdown);
        Assert.Equal("Read requirements is set to Ask for XPR_FW", vm.WhyAsked);
        Assert.True(shown.Last());

        await vm.DenyCommand.ExecuteAsync();
        Assert.Equal("Denied by the user", (await first).Text);
        await Eventually.True(() => vm.Tool == "polarion_list_fields" && vm.Waiting == 0);
        await vm.AllowCommand.ExecuteAsync();
        var answer = await second;
        Assert.NotEqual("Denied by the user", answer.Text);
        await Eventually.True(() => !vm.HasRequest);
        Assert.False(shown.Last());
    }

    [Fact] // Scenario: Stop and resume; tray tooltip
    public async Task Tray_shows_clients_and_approvals_and_stops_and_resumes_all()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        await using var channel = new ManagerChannel(_hub, retryInterval: TimeSpan.FromMilliseconds(100));
        channel.Start();
        channel.SetClientName("Claude Code");
        await Eventually.True(() => _host.Instances.Count == 1);

        var main = new MainViewModel(_ctx);
        main.Load();
        Assert.Equal("Polarion MCP Manager – Server running · 1 client active", main.Tray.Tooltip);
        Assert.Equal("Server running · 1 client active", main.Tray.Status);
        Assert.False(main.Tray.HasOpenApprovals);
        Assert.Equal("Open approvals (0)", main.Tray.PendingMenuText);
        Assert.Equal("POLARION", Assert.Single(main.Tray.Connections).Name);
        Assert.Equal("Stop all server instances", main.Tray.StopMenuText);

        main.Tray.Autostart = true;
        Assert.True(_autostart.IsEnabled);

        await main.Tray.StopAllCommand.ExecuteAsync();
        await Eventually.True(() => channel.IsPaused);
        Assert.True(main.Tray.IsStopped);
        Assert.Equal("Resume all server instances", main.Tray.StopMenuText);
        Assert.Equal("Server paused", main.Tray.Status);
        Assert.Equal(TrayLevel.Warning, main.Tray.OverallLevel);

        await main.Tray.StopAllCommand.ExecuteAsync();
        await Eventually.True(() => !channel.IsPaused);
        Assert.False(main.Tray.IsStopped);
    }

    [Fact] // Scenario: Token reminder
    public void Tray_reminds_of_an_expiring_token_once_per_day()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.EditConnection("POLARION", c => c.TokenExpires = _ctx.Today.AddDays(2));

        var main = new MainViewModel(_ctx);
        main.Load();
        Assert.Equal(TrayLevel.Warning, main.Tray.OverallLevel);
        Assert.Equal("Token expires in 2 days", main.Tray.Connections.Single().Hint);
        Assert.Equal(["Token for POLARION: expires in 2 days"], main.Tray.DueReminders());
        Assert.Empty(main.Tray.DueReminders());
    }

    [Fact] // Scenario: Connection entry
    public void Tray_connection_opens_the_connection()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var main = new MainViewModel(_ctx);
        main.Load();
        main.ShowConnection("POLARION");
        Assert.Equal(Page.Connections, main.Page);
        Assert.Equal("POLARION", main.Connections.Selected?.ShortName);
    }

    [Fact] // Scenarios: All readable; Drill down into write; Back to all projects (spec capability-detection)
    public void Tiles_summarize_rights_and_filter_the_project_table()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        _h.EditProject("POLARION", "XPR_FW", p => { p.WriteEnabled = true; p.Write = Right.Yes; p.Links = Right.No; });
        _h.EditProject("POLARION", "LAB", p => { p.WriteEnabled = true; p.Write = Right.No; p.Links = Right.No; });
        var c = new MainViewModel(_ctx).Connections;
        c.Load("POLARION");

        Assert.Equal(ExpiryLevel.Green, c.ReadTile!.Level);
        Assert.Null(c.ReadTile.Command);
        Assert.Equal(ExpiryLevel.Yellow, c.WriteTile!.Level);
        Assert.Equal("1 of 2 projects", c.WriteTile.Summary);
        Assert.Equal(ExpiryLevel.Red, c.LinksTile!.Level);
        Assert.Equal("Blocked", c.LinksTile.State);
        Assert.Equal(["XPR_FW", "LAB"], c.Selected!.ProjectList.Select(p => p.Id));

        c.FilterCommand.Execute(AccessFilter.Write);
        var row = Assert.Single(c.Projects);
        Assert.Equal("LAB", row.Id);
        Assert.Equal(ProjectRow.Refused, row.Reason);
        Assert.Equal("Only projects where write does not work", c.FilterText);

        c.ShowAllCommand.Execute(null);
        Assert.Equal(2, c.Projects.Count);
        Assert.False(c.Filtered);
    }

    [Fact] // Scenario: Remove in the Manager
    public void Remove_project_asks_first_and_drops_the_row()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        var c = new MainViewModel(_ctx).Connections;
        c.Load("POLARION");

        c.RemoveProjectCommand.Execute(c.Projects.Single(p => p.Id == "LAB"));

        Assert.Equal("Remove LAB from POLARION? Its settings are lost.", _shell.Questions.Last());
        Assert.Equal(["XPR_FW"], c.Projects.Select(p => p.Id));
        Assert.Equal("Project LAB removed from POLARION.", c.Message);
    }

    [Fact] // Scenario: Token may not list projects (spec connections, "Discover projects")
    public void Discover_is_off_when_the_token_may_not_list_projects()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var c = new MainViewModel(_ctx).Connections;
        c.Load("POLARION");
        Assert.True(c.DiscoverCommand.CanExecute(null));

        _h.EditConnection("POLARION", x => x.Detection!.ProjectListScope = CapabilityDetector.ExplicitProjects);
        c.Load("POLARION");

        Assert.True(c.Restricted);
        Assert.False(c.DiscoverCommand.CanExecute(null));
    }

    [Fact] // Scenario: Nothing set up
    public void Without_a_connection_the_main_window_offers_a_new_connection()
    {
        var main = new MainViewModel(_ctx);
        main.Load();

        Assert.Empty(_h.Store.Connections);
        Assert.Equal(Page.Overview, main.Page);
        Assert.True(main.Connections.IsNew);
        Assert.Equal("POLARION", main.Connections.ShortName);
    }

    [Fact] // Scenarios: Existing servers kept; Written configuration; Backup created
    public void Client_configuration_keeps_other_servers_and_holds_no_token()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var file = _ctx.ClientSetup.Locations.ClaudeDesktopConfig;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, """{ "mcpServers": { "other": { "command": "other.exe" } }, "theme": "dark" }""");

        var vm = new ClientsViewModel(_ctx);
        var desktop = vm.Tools[0].Desktop;
        Assert.Equal("not set up", desktop.Status.Text);
        Assert.Equal(McpClientState.NotSetUp, vm.Items.Single(i => i.Kind == McpClientKind.ClaudeDesktop).State);
        desktop.Actions.Single(a => a.Text == "Write to config").Command.Execute(null);

        var text = File.ReadAllText(file);
        Assert.Contains("\"other\"", text);
        Assert.Contains("\"polarion\"", text);
        Assert.Contains("\"theme\"", text);
        Assert.Contains("--stdio", text);
        Assert.DoesNotContain(Harness.Token, text);
        Assert.DoesNotContain("http", text, StringComparison.Ordinal);
        var backup = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(file)!, "*.polarion-mcp-backup-*"));
        Assert.DoesNotContain("\"polarion\"", File.ReadAllText(backup));
        Assert.Equal(("set up", "Green"), (desktop.Status.Text, desktop.Status.Color));
        Assert.Equal(McpClientState.SetUp, vm.Items.Single(i => i.Kind == McpClientKind.ClaudeDesktop).State);
        Assert.StartsWith("Added: Added to", Assert.Single(_shell.Infos), StringComparison.Ordinal);
    }

    [Fact] // Scenario: Broken file
    public void Broken_client_configuration_is_left_unchanged()
    {
        var file = _ctx.ClientSetup.Locations.VsCodeUserConfig;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "{ not json");
        var vm = new ClientsViewModel(_ctx);
        var code = vm.Tools[1].Desktop;
        Assert.Equal(("File faulty", "Red"), (code.Status.Text, code.Status.Color));
        code.Actions.Single(a => a.Text == "User mcp.json").Command.Execute(null);
        Assert.Equal("{ not json", File.ReadAllText(file));
        Assert.StartsWith("Not added: The file was not changed.", Assert.Single(_shell.Errors), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(file)!, "*backup*"));
    }

    [Fact] // Scenarios: WSL path; Claude Code
    public void Copy_commands_for_claude_code_and_opencode()
    {
        var vm = new ClientsViewModel(_ctx);
        vm.Tools[0].Cli.Actions.Single(a => a.Text == "Copy command").Command.Execute(null);
        var openCode = vm.Tools[2].Cli;
        openCode.ShowWslCommand!.Execute(null);
        openCode.Actions.Single(a => a.Text == "Copy JSON").Command.Execute(null);
        Assert.Equal(@"claude mcp add --scope user polarion -- ""C:\Users\max.muster\AppData\Local\PolarionMcp\polarion-mcp.exe"" --stdio", _shell.Copied[0]);
        Assert.Contains("/mnt/c/Users/max.muster/AppData/Local/PolarionMcp/polarion-mcp.exe", _shell.Copied[1], StringComparison.Ordinal);
    }

    [Fact] // Scenario: Active client
    public async Task Overview_lists_five_clients_and_marks_the_active_one()
    {
        var vm = new ClientsViewModel(_ctx);
        Assert.Equal(["Claude Code", "Claude Desktop", "GitHub Copilot CLI", "VS Code / Copilot", "OpenCode"], vm.Items.Select(i => i.Name));
        Assert.All(vm.Items, i => Assert.Equal("not set up", i.StateText));

        await using var channel = new ManagerChannel(_hub, retryInterval: TimeSpan.FromMilliseconds(100));
        channel.Start();
        channel.SetClientName("claude-code");
        await Eventually.True(() => _host.Instances.Any(i => i.ClientName == "claude-code"));
        vm.Refresh();
        Assert.Equal("active", vm.Items.Single(i => i.Kind == McpClientKind.ClaudeCode).StateText);
    }
}
