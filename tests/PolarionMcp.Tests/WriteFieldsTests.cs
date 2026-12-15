using System.Text.Json.Nodes;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Ipc;
using PolarionMcp.Core.Settings;
using PolarionMcp.Core.Tools;

namespace PolarionMcp.Tests;

// spec: write-fields
public sealed class WriteFieldsTests : IDisposable
{
    private const string Tool = "polarion_update_fields";
    private const string Read = "2026-09-01T08:00:00.000Z";

    private readonly Harness _h = RequirementFixture.Create();

    public WriteFieldsTests()
    {
        _h.Polarion.Options["priority"] = [("high", "High"), ("low", "Low")];
        _h.Polarion.Options["status"] = [("open", "Open"), ("done", "Done"), ("approved", "Approved")];
        _h.Polarion.Add("XPR_FW", "XPR-13", "sysReq", "Brake", i => i.Custom["priority"] = "low");
        _h.EditProject("POLARION", "XPR_FW", p => p.WriteEnabled = true);
    }

    public void Dispose() => _h.Dispose();

    private static object Change(string id, object fields, string updated = Read) => new { id, updated, fields };

    private Task<(ToolResult Result, JsonNode? Json)> Update(params (string, object)[] args) =>
        _h.Call(Tool, [("project", "XPR_FW"), .. args]);

    private FakeWorkItem Item(string id) => _h.Polarion.Items.Single(i => i.Id == id);

    [Fact] // Scenario: Write switch off
    public async Task Write_switch_off_blocks_and_sends_nothing()
    {
        _h.EditProject("POLARION", "XPR_FW", p => p.WriteEnabled = false);
        var (r, _) = await Update(("changes", new[] { Change("XPR-12", new { status = "done" }) }));
        Assert.True(r.IsError);
        Assert.Contains("blocked", r.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_h.Polarion.Writes);
    }

    [Fact] // Scenario: Single requirement with approval
    public async Task Single_change_is_asked_with_old_and_new_value_and_applied()
    {
        var (r, json) = await Update(("changes", new[] { Change("XPR-12", new { status = "done" }) }));
        Assert.False(r.IsError, r.Text);
        Assert.Equal("done", Item("XPR-12").Status);
        var ask = Assert.Single(_h.Manager.Requests);
        Assert.Equal("Claude Code wants to change 1 requirement in XPR_FW", ask.Title);
        Assert.Equal(new ApprovalChange("XPR-12", "status", "open", "done"), Assert.Single(ask.Changes!));
        Assert.Equal(["XPR-12"], json!["updated"].Strings());
        var jobId = json["jobId"]!.GetValue<string>();

        var record = _h.Records().Single(x => x.Outcome == AuditOutcome.Ok && x.Tool != "rights");
        Assert.True(record.IsWrite);
        Assert.Equal(jobId, record.JobId);
        Assert.Equal(["XPR-12"], record.ItemIds);
        Assert.Equal(["status"], record.FieldIds);
        var patch = Assert.Single(_h.Polarion.Writes);
        Assert.Equal(HttpMethod.Patch, patch.Method);
        Assert.Equal("/projects/XPR_FW/workitems/XPR-12", patch.Path);
    }

    [Fact] // Scenario: Audit log holds no values
    public async Task Log_holds_ids_but_no_values()
    {
        await Update(("changes", new[] { Change("XPR-12", new { title = "Secret new title" }) }));
        Assert.Equal("Secret new title", Item("XPR-12").Title);
        var text = _h.AllFileText();
        Assert.DoesNotContain("Secret new title", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Emergency stop", text, StringComparison.Ordinal);
        Assert.Contains("XPR-12", text, StringComparison.Ordinal);
    }

    [Fact] // Scenario: Changed since read
    public async Task Requirement_changed_since_read_is_skipped()
    {
        var (r, json) = await Update(("changes", new[] { Change("XPR-12", new { status = "done" }, "2026-08-01T08:00:00.000Z") }));
        Assert.False(r.IsError, r.Text);
        Assert.Empty(_h.Polarion.Writes);
        Assert.Contains("changed since you read it", json!["skipped"]![0]!["reason"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("open", Item("XPR-12").Status);
    }

    [Fact] // Scenario: Package needs a preview
    public async Task Package_previews_first_without_approval_then_applies_with_preview_id()
    {
        var changes = new[] { Change("XPR-12", new { priority = "low" }), Change("XPR-13", new { priority = "high" }) };
        var (preview, json) = await Update(("changes", changes));
        Assert.False(preview.IsError, preview.Text);
        Assert.Empty(_h.Polarion.Writes);
        Assert.Empty(_h.Manager.Requests);
        Assert.Equal(2, json!["changes"]!.AsArray().Count);
        Assert.Equal("high", json["changes"]![0]!["old"]!.GetValue<string>());
        var previewId = json["previewId"]!.GetValue<string>();

        var (wrong, _) = await Update(("changes", changes), ("dryRun", false), ("previewId", "p-0000000000000000"));
        Assert.True(wrong.IsError);
        Assert.Contains("does not match", wrong.Text, StringComparison.Ordinal);

        var (missing, _) = await Update(("changes", changes), ("dryRun", false));
        Assert.True(missing.IsError);
        Assert.Contains("dryRun true first", missing.Text, StringComparison.Ordinal);

        var (apply, applied) = await Update(("changes", changes), ("dryRun", false), ("previewId", previewId));
        Assert.False(apply.IsError, apply.Text);
        Assert.Equal(["XPR-12", "XPR-13"], applied!["updated"].Strings());
        Assert.Equal("low", Item("XPR-12").Custom["priority"]);
        Assert.Equal("high", Item("XPR-13").Custom["priority"]);
        Assert.Equal(2, Assert.Single(_h.Manager.Requests).Changes!.Count);
    }

    [Fact] // Scenario: Unknown or read-only field
    public async Task Unknown_and_read_only_fields_are_refused_before_any_write()
    {
        var (unknown, _) = await Update(("changes", new[] { Change("XPR-12", new { colour = "red" }) }));
        Assert.True(unknown.IsError);
        Assert.Contains("Unknown field “colour”", unknown.Text, StringComparison.Ordinal);
        Assert.Contains("Writable fields:", unknown.Text, StringComparison.Ordinal);

        var (type, _) = await Update(("changes", new[] { Change("XPR-12", new { type = "testcase" }) }));
        Assert.True(type.IsError);
        Assert.Contains("cannot be written", type.Text, StringComparison.Ordinal);
        Assert.Empty(_h.Polarion.Writes);
    }

    [Fact] // Scenario: Value not allowed
    public async Task Enum_value_outside_the_allowed_values_is_refused()
    {
        var (r, _) = await Update(("changes", new[] { Change("XPR-12", new { status = "Approved" }) }));
        Assert.True(r.IsError);
        Assert.Contains("use the value ID “approved”", r.Text, StringComparison.Ordinal);

        var (r2, _) = await Update(("changes", new[] { Change("XPR-12", new { status = "finished" }) }));
        Assert.Contains("Allowed: open, done, approved", r2.Text, StringComparison.Ordinal);
        Assert.Empty(_h.Polarion.Writes);
    }

    [Fact] // Scenario: Denied
    public async Task Denied_change_writes_nothing()
    {
        _h.Manager.Outcome = ApprovalOutcome.Denied;
        var (r, _) = await Update(("changes", new[] { Change("XPR-12", new { status = "done" }) }));
        Assert.True(r.IsError);
        Assert.Equal("Denied by the user", r.Text);
        Assert.Empty(_h.Polarion.Writes);
        Assert.Contains(_h.Records(), x => x.Outcome == AuditOutcome.Denied && x.IsWrite);
    }

    [Fact] // Scenario: Token without write access
    public async Task No_write_access_is_reported_and_stops_the_job()
    {
        _h.Polarion.WriteForbidden.Add("XPR_FW");
        var changes = new[] { Change("XPR-12", new { status = "done" }), Change("XPR-13", new { status = "done" }) };
        var (_, preview) = await Update(("changes", changes));
        var (r, json) = await Update(("changes", changes), ("dryRun", false), ("previewId", preview!["previewId"]!.GetValue<string>()));
        Assert.False(r.IsError, r.Text);
        Assert.Equal("Token has no write access in XPR_FW", json!["failed"]![0]!["error"]!.GetValue<string>());
        Assert.StartsWith("not attempted", json["skipped"]![0]!["reason"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Single(_h.Polarion.Writes);
    }

    [Fact] // Scenario: Write refused (spec capability-detection)
    public async Task A_403_marks_write_no_and_removes_the_write_tools()
    {
        _h.Polarion.WriteForbidden.Add("XPR_FW");
        await Update(("changes", new[] { Change("XPR-12", new { status = "done" }) }));

        Assert.Equal(Right.No, Project().Write);
        Assert.Equal(Right.Unknown, Project().Links);
        var record = _h.Records().Single(x => x.Tool == "rights");
        Assert.Equal("Write: no", record.Result);
        Assert.Equal("XPR_FW", record.Project);
        var again = await Update(("changes", new[] { Change("XPR-12", new { status = "done" }) }));
        Assert.True(again.Result.IsError);
        Assert.Contains("Blocked for XPR_FW", again.Result.Text, StringComparison.Ordinal);
    }

    [Fact] // Scenario: First accepted write
    public async Task An_accepted_write_marks_write_yes()
    {
        await Update(("changes", new[] { Change("XPR-12", new { status = "done" }) }));

        Assert.Equal(Right.Yes, Project().Write);
        Assert.NotNull(Project().RightsLearnedAt);
    }

    [Fact] // Scenario: Other error
    public async Task Another_error_leaves_write_unknown()
    {
        _h.Polarion.RefusePatch.Add("XPR-12");
        await Update(("changes", new[] { Change("XPR-12", new { status = "done" }) }));

        Assert.Equal(Right.Unknown, Project().Write);
        Assert.DoesNotContain(_h.Records(), x => x.Tool == "rights");
    }

    private ProjectSettings Project() => _h.Store.Find("POLARION")!.FindProject("XPR_FW")!;

    [Fact] // Scenario: One item refused by Polarion
    public async Task A_refused_item_fails_alone()
    {
        _h.Polarion.RefusePatch.Add("XPR-12");
        var changes = new[] { Change("XPR-12", new { status = "done" }), Change("XPR-13", new { status = "done" }) };
        var (_, preview) = await Update(("changes", changes));
        var (_, json) = await Update(("changes", changes), ("dryRun", false), ("previewId", preview!["previewId"]!.GetValue<string>()));
        Assert.Equal(["XPR-13"], json!["updated"].Strings());
        Assert.Contains("Workflow does not allow", json["failed"]![0]!["error"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact] // Scenario: Limit per call
    public async Task More_requirements_than_the_limit_are_refused()
    {
        new SettingsStore(_h.Paths).Save(new ServerSettings { WriteLimit = 1 });
        var (r, _) = await Update(("changes", new[] { Change("XPR-12", new { status = "done" }), Change("XPR-13", new { status = "done" }) }));
        Assert.True(r.IsError);
        Assert.Contains("At most 1 requirements per call", r.Text, StringComparison.Ordinal);
    }

    [Fact] // Scenario: Rich text from plain text
    public async Task Description_takes_plain_text_and_is_escaped()
    {
        await Update(("changes", new[] { Change("XPR-12", new { description = "Stop <now>\n\nwithin 2 s" }) }));
        Assert.Equal("<p>Stop &lt;now&gt;</p><p>within 2 s</p>", Item("XPR-12").Description);
    }

    [Fact] // Scenario: Requirements only
    public async Task Work_items_that_are_no_requirements_fail()
    {
        var (r, json) = await Update(("changes", new[] { Change("XPR-900", new { status = "done" }) }));
        Assert.False(r.IsError, r.Text);
        Assert.Equal("not a requirement", json!["failed"]![0]!["error"]!.GetValue<string>());
        Assert.Empty(_h.Polarion.Writes);
    }

    [Fact] // Scenario: Undo
    public async Task Undo_sets_the_old_values_again_once()
    {
        var (_, json) = await Update(("changes", new[] { Change("XPR-12", new { status = "done", title = "New title" }) }));
        var jobId = json!["jobId"]!.GetValue<string>();
        var undo = new UndoService(_h.Store, _h.Clients, new WriteJournal(_h.Paths, _h.Protector), _h.Audit);
        var plan = await undo.PlanAsync(jobId, TestContext.Current.CancellationToken);
        Assert.Contains(plan.Lines, l => l is { Id: "XPR-12", What: "status", Now: "done", Back: "open" });
        var result = await undo.ExecuteAsync(plan, "Polarion MCP Manager", TestContext.Current.CancellationToken);
        Assert.Equal(1, result.Undone);
        Assert.Equal("open", Item("XPR-12").Status);
        Assert.Equal("Emergency stop", Item("XPR-12").Title);
        Assert.Contains(_h.Records(), r => r.Tool == UndoService.AuditTool && r.JobId == jobId && r.Outcome == AuditOutcome.Ok);
        await Assert.ThrowsAsync<PolarionMcp.Core.Connections.ConfigurationException>(() => undo.PlanAsync(jobId, TestContext.Current.CancellationToken));
    }

    [Fact] // Scenario: Undo skips items changed since
    public async Task Undo_leaves_items_changed_since_the_job()
    {
        var (_, json) = await Update(("changes", new[] { Change("XPR-12", new { status = "done" }) }));
        Item("XPR-12").Updated = Item("XPR-12").Updated.AddHours(1);
        var undo = new UndoService(_h.Store, _h.Clients, new WriteJournal(_h.Paths, _h.Protector), _h.Audit);
        var plan = await undo.PlanAsync(json!["jobId"]!.GetValue<string>(), TestContext.Current.CancellationToken);
        Assert.False(plan.HasWork);
        Assert.Contains("changed since the job", Assert.Single(plan.Skipped).Reason, StringComparison.Ordinal);
    }

    [Fact] // Scenario: Undo data is encrypted
    public async Task Undo_data_holds_the_old_values_encrypted()
    {
        await Update(("changes", new[] { Change("XPR-12", new { title = "New title" }) }));
        var file = Assert.Single(Directory.GetFiles(_h.Paths.ChangesDirectory));
        Assert.StartsWith("FAKE", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(file)[..4]), StringComparison.Ordinal);
        Assert.DoesNotContain("Emergency stop", File.ReadAllText(file), StringComparison.Ordinal);
    }

    [Fact] // Scenario: Tool listing
    public void Write_tool_is_listed_only_where_writing_is_on()
    {
        Assert.Contains(_h.Executor().VisibleTools(), t => t.Tool.Name == Tool);
        Assert.Contains("Writing is switched on for: XPR_FW", _h.Executor().Instructions(), StringComparison.Ordinal);
        _h.EditProject("POLARION", "XPR_FW", p => p.WriteEnabled = false);
        Assert.DoesNotContain(_h.Executor().VisibleTools(), t => t.Tool.Name == Tool);
    }
}
