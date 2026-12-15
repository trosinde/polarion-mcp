using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Ipc;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Core.Tools;

namespace PolarionMcp.Tests;

// design D6
public sealed class ToolCatalogTests
{
    [Fact]
    public void Catalogue_holds_all_tools_in_their_groups()
    {
        var byName = ToolCatalog.All.ToDictionary(t => t.Name, t => t.Group);
        Assert.Equal(ToolGroup.System, byName["polarion_list_projects"]);
        Assert.Equal(ToolGroup.System, byName["polarion_ping"]);
        Assert.Equal(ToolGroup.ReadStructure, byName["polarion_list_documents"]);
        Assert.Equal(ToolGroup.ReadStructure, byName["polarion_list_fields"]);
        Assert.Equal(ToolGroup.ReadRequirements, byName["polarion_list_requirement_ids"]);
        Assert.Equal(ToolGroup.ReadRequirements, byName["polarion_get_requirements"]);
        Assert.Equal(ToolGroup.ReadRequirements, byName["polarion_get_links"]);
        Assert.Equal(ToolGroup.ReadHistory, byName["polarion_get_history"]);
        Assert.Equal(ToolGroup.WriteRequirements, byName["polarion_update_fields"]);
        Assert.Equal(ToolGroup.WriteRequirements, byName["polarion_set_links"]);
        Assert.Equal(ToolGroup.WriteRequirements, byName["polarion_create_requirements"]);
        Assert.Equal(ToolGroup.WriteRequirements, byName["polarion_delete_requirements"]);
        Assert.All(ToolCatalog.All, t => Assert.StartsWith("polarion_", t.Name));
        Assert.Equal(["polarion_create_requirements", "polarion_delete_requirements", "polarion_set_links", "polarion_update_fields"], ToolCatalog.All.Where(t => t.IsWrite).Select(t => t.Name).Order());
    }

    [Fact]
    public void All_tools_but_history_are_implemented()
    {
        Assert.Equal(["polarion_get_history"], ToolCatalog.All.Where(t => !t.IsImplemented).Select(t => t.Name));
        Assert.Equal(Tools.SystemToolNames.Order(), ToolCatalog.All.Where(t => t.Group == ToolGroup.System).Select(t => t.Name).Order());
    }
}

// spec: tool-permissions
public sealed class PermissionTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private static PermissionMode Mode(PermissionSettings s, string tool, ToolGroup g, string? conn = "POLARION", string? project = "XPR_FW") =>
        PermissionResolver.FromHierarchy(s, tool, g, conn, project);

    [Fact] // Scenario: Project overrides tool
    public void Project_overrides_tool()
    {
        var s = new PermissionSettings();
        s.Global.Tools["polarion_get_requirements"] = PermissionMode.Allowed;
        s.Projects["POLARION/XPR_FW"] = new LevelModes { Tools = { ["polarion_get_requirements"] = PermissionMode.Ask } };
        Assert.Equal(PermissionMode.Ask, Mode(s, "polarion_get_requirements", ToolGroup.ReadRequirements));
        Assert.Equal(PermissionMode.Allowed, Mode(s, "polarion_get_requirements", ToolGroup.ReadRequirements, project: "LAB"));
    }

    [Fact]
    public void Deepest_level_wins_in_the_specified_order()
    {
        var s = new PermissionSettings();
        const string t = "polarion_get_links";
        const ToolGroup g = ToolGroup.ReadRequirements;
        Assert.Equal(PermissionMode.Allowed, Mode(s, t, g)); // default
        s.Global.Groups[g] = PermissionMode.Blocked;
        Assert.Equal(PermissionMode.Blocked, Mode(s, t, g)); // group
        s.Global.Tools[t] = PermissionMode.Ask;
        Assert.Equal(PermissionMode.Ask, Mode(s, t, g)); // tool
        s.Connections["POLARION"] = new LevelModes { Groups = { [g] = PermissionMode.Allowed } };
        Assert.Equal(PermissionMode.Allowed, Mode(s, t, g)); // connection+group
        s.Connections["POLARION"].Tools[t] = PermissionMode.Blocked;
        Assert.Equal(PermissionMode.Blocked, Mode(s, t, g)); // connection+tool
        s.Projects["POLARION/XPR_FW"] = new LevelModes { Groups = { [g] = PermissionMode.Ask } };
        Assert.Equal(PermissionMode.Ask, Mode(s, t, g)); // project+group
        s.Projects["POLARION/XPR_FW"].Tools[t] = PermissionMode.Allowed;
        Assert.Equal(PermissionMode.Allowed, Mode(s, t, g)); // project+tool
    }

    [Fact] // Scenario: Fresh install
    public void Defaults_read_allowed_write_ask()
    {
        var s = _h.Permissions.Get();
        Assert.Equal(PermissionMode.Allowed, Mode(s, "x", ToolGroup.ReadStructure));
        Assert.Equal(PermissionMode.Allowed, Mode(s, "x", ToolGroup.ReadRequirements));
        Assert.Equal(PermissionMode.Allowed, Mode(s, "x", ToolGroup.ReadHistory));
        Assert.Equal(PermissionMode.Ask, Mode(s, "x", ToolGroup.WriteRequirements));
    }

    [Fact] // Requirement: Groups and safe defaults – missing group gets its default
    public void Missing_group_in_saved_file_gets_default()
    {
        var s = new PermissionSettings();
        s.Global.Groups[ToolGroup.ReadStructure] = PermissionMode.Ask;
        _h.Permissions.Save(s);
        var loaded = new PermissionStore(_h.Paths).Get();
        Assert.Equal(PermissionMode.Ask, Mode(loaded, "x", ToolGroup.ReadStructure));
        Assert.Equal(PermissionMode.Ask, Mode(loaded, "x", ToolGroup.WriteRequirements));
    }

    [Fact] // Scenario: System not configurable
    public async Task System_tools_cannot_be_blocked()
    {
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(_h.Root).FullName, "permissions.json"),
            """{"schema":1,"global":{"groups":{"System":"Blocked"},"tools":{"polarion_ping":"Blocked"}}}""");
        var store = new PermissionStore(_h.Paths);
        store.Get();
        Assert.Contains(store.Warnings, w => w.Contains("polarion_ping"));
        var executor = new ToolExecutor(_h.Store, _h.Clients, _h.Audit, store, _h.Manager);
        Assert.Contains(executor.VisibleTools(), t => t.Tool.Name == "polarion_ping");
        var r = await executor.ExecuteAsync("polarion_ping", null, "Claude Code", TestContext.Current.CancellationToken);
        Assert.False(r.IsError, r.Text);
    }

    [Fact] // Scenario: Write switch off
    public void Write_switch_off_blocks_write_tools()
    {
        var project = new ProjectSettings { Id = "XPR_FW", WriteEnabled = false };
        var s = new PermissionSettings();
        s.Global.Groups[ToolGroup.WriteRequirements] = PermissionMode.Allowed;
        var e = PermissionResolver.Effective(s, "polarion_update_fields", ToolGroup.WriteRequirements, new Connection { ShortName = "POLARION" }, project);
        Assert.Equal(new EffectiveMode(PermissionMode.Blocked, "Blocked for XPR_FW"), e);

        project.WriteEnabled = true;
        Assert.Equal(PermissionMode.Allowed, PermissionResolver.Effective(s, "polarion_update_fields", ToolGroup.WriteRequirements, new Connection { ShortName = "POLARION" }, project).Mode);

        project.Write = Right.No; // the token's right is never extended
        Assert.Equal(PermissionMode.Blocked, PermissionResolver.Effective(s, "polarion_update_fields", ToolGroup.WriteRequirements, new Connection { ShortName = "POLARION" }, project).Mode);
    }

    [Fact] // Scenario: Not visible
    public async Task Hidden_project_is_refused()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        _h.EditProject("POLARION", "LAB", p => p.Visible = false);
        var r = await _h.Executor(TestTools.Catalog(TestTools.Read())).ExecuteAsync("polarion_test_read", Args.Of(("project", "LAB")), "Claude Code", TestContext.Current.CancellationToken);
        Assert.Equal("No access to LAB", r.Text);
        Assert.Empty(_h.Polarion.Requests);
    }

    [Fact] // Requirement: Effective mode – "?" does not restrict
    public void Unknown_write_right_does_not_restrict()
    {
        var project = new ProjectSettings { Id = "XPR_FW", WriteEnabled = true, Write = Right.Unknown };
        var e = PermissionResolver.Effective(new PermissionSettings(), "polarion_update_fields", ToolGroup.WriteRequirements, new Connection { ShortName = "POLARION" }, project);
        Assert.Equal(PermissionMode.Ask, e.Mode);
    }

    [Fact] // Scenario: Group blocked everywhere
    public void Group_blocked_everywhere_is_not_listed()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var s = new PermissionSettings();
        s.Global.Groups[ToolGroup.ReadRequirements] = PermissionMode.Blocked;
        _h.Permissions.Save(s);
        Assert.DoesNotContain(_h.Executor(TestTools.Catalog(TestTools.Read())).VisibleTools(), t => t.Tool.Name == "polarion_test_read");
    }

    [Fact] // Requirement: Filtered tool listing – partly blocked tool names the projects
    public void Partly_blocked_tool_names_the_projects()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        var s = new PermissionSettings();
        s.Projects["POLARION/LAB"] = new LevelModes { Groups = { [ToolGroup.ReadRequirements] = PermissionMode.Blocked } };
        _h.Permissions.Save(s);
        var t = _h.Executor(TestTools.Catalog(TestTools.Read())).VisibleTools().Single(t => t.Tool.Name == "polarion_test_read");
        Assert.Contains("Not available in: LAB.", t.Description);
    }

    [Fact] // Requirement: Filtered tool listing – every change triggers list_changed
    public void Permission_change_changes_the_listing_signature()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var executor = _h.Executor(TestTools.Catalog(TestTools.Read()));
        var before = executor.ListingSignature();
        var s = new PermissionSettings();
        s.Global.Groups[ToolGroup.ReadRequirements] = PermissionMode.Blocked;
        _h.Permissions.Save(s);
        Assert.NotEqual(before, executor.ListingSignature());
    }

    [Fact] // Scenario: Unlisted tool called by name
    public async Task Blocked_call_is_rejected_and_logged()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var s = new PermissionSettings();
        s.Global.Groups[ToolGroup.ReadRequirements] = PermissionMode.Blocked;
        _h.Permissions.Save(s);
        var r = await _h.Executor(TestTools.Catalog(TestTools.Read())).ExecuteAsync("polarion_test_read", Args.Of(("project", "XPR_FW")), "Claude Code", TestContext.Current.CancellationToken);
        Assert.True(r.IsError);
        Assert.Equal("Tool blocked", r.Text);
        var rec = _h.Records().Single();
        Assert.Equal(AuditOutcome.Blocked, rec.Outcome);
        Assert.Equal("blocked", rec.Result);
        Assert.Empty(_h.Polarion.Requests);
    }
}

// design D2: the guardrail pipeline
public sealed class ToolPipelineTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private ToolExecutor Executor(IManagerChannel? manager = null) => _h.Executor(TestTools.Catalog(TestTools.Read()), manager);

    private void AskForReads()
    {
        var s = new PermissionSettings();
        s.Global.Groups[ToolGroup.ReadRequirements] = PermissionMode.Ask;
        _h.Permissions.Save(s);
    }

    [Fact]
    public async Task Allowed_call_runs_and_is_logged()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var r = await Executor().ExecuteAsync("polarion_test_read", Args.Of(("project", "xpr_fw")), "Claude Code", TestContext.Current.CancellationToken);
        Assert.False(r.IsError, r.Text);
        Assert.Equal("""{"count":2}""", r.Text);
        var rec = _h.Records().Single();
        Assert.Equal(("Claude Code", "polarion_test_read", "POLARION", "XPR_FW", 2, "OK"), (rec.Client, rec.Tool, rec.Connection, rec.Project, rec.Items, rec.Result));
    }

    [Fact] // approval-flow, Scenario: Approved
    public async Task Ask_runs_after_approval_with_pending_record()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        AskForReads();
        var r = await Executor().ExecuteAsync("polarion_test_read", Args.Of(("project", "XPR_FW")), "Claude Code", TestContext.Current.CancellationToken);
        Assert.False(r.IsError, r.Text);
        var req = _h.Manager.Requests.Single();
        Assert.Equal(("Claude Code", "polarion_test_read", "POLARION", "XPR_FW"), (req.Client, req.Tool, req.Connection, req.Project));
        Assert.Equal("Claude Code wants to read data in XPR_FW", req.Title);
        Assert.Equal([AuditOutcome.Pending, AuditOutcome.Ok], _h.Records().Select(x => x.Outcome));
        Assert.Equal("waiting for approval", _h.Records()[0].Result);
    }

    [Theory] // approval-flow: Denied, No answer, Manager closed
    [InlineData(ApprovalOutcome.Denied, "Denied by the user")]
    [InlineData(ApprovalOutcome.TimedOut, "No answer – denied")]
    [InlineData(ApprovalOutcome.ManagerUnavailable, "Polarion MCP Manager not running – approval not possible")]
    public async Task Ask_without_approval_does_not_reach_polarion(ApprovalOutcome outcome, string text)
    {
        _h.AddConnection("POLARION", "XPR_FW");
        AskForReads();
        _h.Manager.Outcome = outcome;
        var r = await Executor().ExecuteAsync("polarion_test_read", Args.Of(("project", "XPR_FW")), "Claude Code", TestContext.Current.CancellationToken);
        Assert.True(r.IsError);
        Assert.Equal(text, r.Text);
        Assert.Equal("denied", _h.Records()[^1].Result);
        Assert.Empty(_h.Polarion.Requests);
    }

    [Fact] // approval-flow, Scenario: Manager closed (real channel without a Manager)
    public async Task Allowed_calls_work_without_manager()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var r = await Executor(new NoManagerChannel()).ExecuteAsync("polarion_test_read", Args.Of(("project", "XPR_FW")), "Claude Code", TestContext.Current.CancellationToken);
        Assert.False(r.IsError, r.Text);
    }

    [Fact] // approval-flow, Scenario: Paused
    public async Task Paused_calls_are_rejected()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.Manager.IsPaused = true;
        var r = await Executor().ExecuteAsync("polarion_list_projects", null, "Claude Code", TestContext.Current.CancellationToken);
        Assert.Equal("Paused by the user", r.Text);
        _h.Manager.IsPaused = false;
        Assert.False((await Executor().ExecuteAsync("polarion_list_projects", null, "Claude Code", TestContext.Current.CancellationToken)).IsError);
    }

    [Fact] // mcp-server, Scenario: Error does not stop the server
    public async Task Handler_exception_becomes_a_tool_error()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var boom = new ToolDefinition("polarion_test_boom", ToolGroup.ReadRequirements, "x", ctx => SchemaBuilder.Object(SchemaBuilder.Project(ctx)),
            _ => throw new InvalidOperationException("kaputt"));
        var executor = _h.Executor(TestTools.Catalog(boom, TestTools.Read()));
        var r = await executor.ExecuteAsync("polarion_test_boom", Args.Of(("project", "XPR_FW")), "Claude Code", TestContext.Current.CancellationToken);
        Assert.True(r.IsError);
        Assert.Contains("kaputt", r.Text);
        Assert.False((await executor.ExecuteAsync("polarion_test_read", Args.Of(("project", "XPR_FW")), "Claude Code", TestContext.Current.CancellationToken)).IsError);
    }

    [Fact] // polarion-adapter, Scenario: Expired token
    public async Task Unauthorized_call_marks_the_connection_red()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.Polarion.Override("/workitems", System.Net.HttpStatusCode.Unauthorized);
        var r = await Executor().ExecuteAsync("polarion_test_read", Args.Of(("project", "XPR_FW")), "Claude Code", TestContext.Current.CancellationToken);
        Assert.Equal("401 Token expired or invalid", r.Text);
        Assert.NotNull(_h.Store.Find("POLARION")!.Unauthorized);
        Assert.Equal(ExpiryLevel.Red, ExpiryStatus.For(_h.Store.Find("POLARION")!, DateOnly.FromDateTime(DateTime.Today)).Level);
    }

    [Fact]
    public async Task Unknown_tool_is_an_error()
    {
        var r = await Executor().ExecuteAsync("polarion_get_history", null, "Claude Code", TestContext.Current.CancellationToken);
        Assert.Equal("Unknown tool “polarion_get_history”", r.Text);
    }
}
