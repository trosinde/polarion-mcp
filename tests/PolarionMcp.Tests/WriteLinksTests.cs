using System.Text.Json.Nodes;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Ipc;
using PolarionMcp.Core.Tools;

namespace PolarionMcp.Tests;

// spec: write-links
public sealed class WriteLinksTests : IDisposable
{
    private const string Tool = "polarion_set_links";

    private readonly Harness _h = RequirementFixture.Create();

    public WriteLinksTests()
    {
        _h.Polarion.Add("XPR_FW", "XPR-13", "sysReq", "Brake");
        _h.EditProject("POLARION", "XPR_FW", p => p.WriteEnabled = true);
    }

    public void Dispose() => _h.Dispose();

    private static object Link(string id, string role, string target, string action = "add") => new { id, role, target, action };

    private Task<(ToolResult Result, JsonNode? Json)> Set(params (string, object)[] args) =>
        _h.Call(Tool, [("project", "XPR_FW"), .. args]);

    private List<(string Role, string Project, string Id)> Links(string id) => _h.Polarion.Items.Single(i => i.Id == id).Links;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact] // Scenario: Add one link
    public async Task One_link_is_asked_and_added()
    {
        var (r, json) = await Set(("links", new[] { Link("XPR-13", "verifies", "XPR-40") }));
        Assert.False(r.IsError, r.Text);
        Assert.Contains(("verifies", "XPR_FW", "XPR-40"), Links("XPR-13"));
        var ask = Assert.Single(_h.Manager.Requests);
        Assert.Equal("Claude Code wants to change 1 link in XPR_FW", ask.Title);
        Assert.Equal("add link XPR-40 (verifies)", Assert.Single(ask.Changes!).Field);
        Assert.Equal("Links: yes", _h.Records().Single(x => x.Tool == "rights").Result);
        var record = _h.Records().Single(x => x.Outcome == AuditOutcome.Ok && x.Tool != "rights");
        Assert.Equal(json!["jobId"]!.GetValue<string>(), record.JobId);
        Assert.Equal(["XPR-13"], record.ItemIds);
        Assert.Equal(["linkedWorkItems"], record.FieldIds);
    }

    [Fact] // Scenario: Remove a link
    public async Task Link_is_removed()
    {
        var (r, _) = await Set(("links", new[] { Link("XPR-12", "parent", "XPR-40", "remove") }));
        Assert.False(r.IsError, r.Text);
        Assert.Empty(Links("XPR-12"));
    }

    [Fact] // Scenario: Existing or missing link
    public async Task Existing_link_and_missing_link_are_skipped()
    {
        var links = new[] { Link("XPR-12", "parent", "XPR-40"), Link("XPR-12", "verifies", "XPR-13", "remove") };
        var (r, json) = await Set(("links", links), ("dryRun", true));
        Assert.False(r.IsError, r.Text);
        Assert.Null(json!["previewId"]);
        var reasons = json["skipped"]!.AsArray().Select(s => s!["reason"]!.GetValue<string>()).ToList();
        Assert.Equal(["link exists already", "no such link"], reasons);
    }

    [Fact] // Scenario: Several links need a preview
    public async Task Several_links_need_a_matching_preview()
    {
        var links = new[] { Link("XPR-13", "verifies", "XPR-40"), Link("XPR-13", "relates_to", "LAB/LAB-1") };
        var (_, preview) = await Set(("links", links));
        Assert.Empty(_h.Polarion.Writes);
        Assert.Empty(_h.Manager.Requests);
        Assert.Equal(["XPR-40 (verifies)", "LAB/LAB-1 (relates_to)"], preview!["changes"]!.AsArray().Select(c => c!["link"]!.GetValue<string>()));

        var (wrong, _) = await Set(("links", links[..1]), ("dryRun", false), ("previewId", preview["previewId"]!.GetValue<string>()));
        Assert.False(wrong.IsError, wrong.Text); // a single link needs no preview

        var (r, json) = await Set(("links", links), ("dryRun", false), ("previewId", preview["previewId"]!.GetValue<string>()));
        Assert.False(r.IsError, r.Text);
        Assert.Single(json!["changed"]!.AsArray());
        Assert.Contains(("relates_to", "LAB", "LAB-1"), Links("XPR-13"));
    }

    [Fact] // Scenario: Unknown role or target
    public async Task Unknown_role_target_and_project_are_refused()
    {
        var (role, _) = await Set(("links", new[] { Link("XPR-13", "blocks", "XPR-40") }));
        Assert.True(role.IsError);
        Assert.Contains("Unknown link role “blocks”", role.Text, StringComparison.Ordinal);

        var (project, _) = await Set(("links", new[] { Link("XPR-13", "verifies", "NOPE/N-1") }));
        Assert.True(project.IsError);
        Assert.Contains("Target project “NOPE” is not available", project.Text, StringComparison.Ordinal);

        var (target, json) = await Set(("links", new[] { Link("XPR-13", "verifies", "XPR-999") }));
        Assert.False(target.IsError, target.Text);
        Assert.Equal("target not found", json!["failed"]![0]!["error"]!.GetValue<string>());
        Assert.Empty(_h.Polarion.Writes);
    }

    [Fact] // Scenario: Requirements only
    public async Task Links_start_only_from_requirements()
    {
        var (r, json) = await Set(("links", new[] { Link("XPR-900", "verifies", "XPR-40") }));
        Assert.False(r.IsError, r.Text);
        Assert.Equal("not a requirement", json!["failed"]![0]!["error"]!.GetValue<string>());
        Assert.Empty(_h.Polarion.Writes);
    }

    [Fact] // Scenario: Token without write access
    public async Task No_write_access_stops_the_job()
    {
        _h.Polarion.WriteForbidden.Add("XPR_FW");
        var links = new[] { Link("XPR-13", "verifies", "XPR-40"), Link("XPR-13", "relates_to", "XPR-12") };
        var (_, preview) = await Set(("links", links));
        var (_, json) = await Set(("links", links), ("dryRun", false), ("previewId", preview!["previewId"]!.GetValue<string>()));
        Assert.Equal("Token has no write access in XPR_FW", json!["failed"]![0]!["error"]!.GetValue<string>());
        Assert.StartsWith("not attempted", json["skipped"]![0]!["reason"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact] // Scenario: Denied
    public async Task Denied_link_change_writes_nothing()
    {
        _h.Manager.Outcome = ApprovalOutcome.Denied;
        var (r, _) = await Set(("links", new[] { Link("XPR-13", "verifies", "XPR-40") }));
        Assert.Equal("Denied by the user", r.Text);
        Assert.Empty(_h.Polarion.Writes);
    }

    [Fact] // Scenario: Undo links
    public async Task Undo_removes_added_and_restores_removed_links()
    {
        var links = new[] { Link("XPR-12", "verifies", "XPR-13"), Link("XPR-12", "parent", "XPR-40", "remove") };
        var (_, preview) = await Set(("links", links));
        var (_, json) = await Set(("links", links), ("dryRun", false), ("previewId", preview!["previewId"]!.GetValue<string>()));
        Assert.Equal([("verifies", "XPR_FW", "XPR-13")], Links("XPR-12"));

        var undo = new UndoService(_h.Store, _h.Clients, new WriteJournal(_h.Paths, _h.Protector), _h.Audit);
        var plan = await undo.PlanAsync(json!["jobId"]!.GetValue<string>(), Ct);
        Assert.Equal(["remove link XPR_FW/XPR-13 (verifies)", "add link XPR_FW/XPR-40 (parent)"], plan.Lines.Select(l => l.What));
        var result = await undo.ExecuteAsync(plan, "Polarion MCP Manager", Ct);
        Assert.Equal(1, result.Undone);
        Assert.Equal([("parent", "XPR_FW", "XPR-40")], Links("XPR-12"));
    }

    [Fact] // Scenario: Tool listing
    public void Link_tool_is_listed_only_where_writing_is_on()
    {
        Assert.Contains(_h.Executor().VisibleTools(), t => t.Tool.Name == Tool);
        _h.EditProject("POLARION", "XPR_FW", p => p.WriteEnabled = false);
        Assert.DoesNotContain(_h.Executor().VisibleTools(), t => t.Tool.Name == Tool);
    }
}
