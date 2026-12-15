using System.Text.Json.Nodes;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Tools;

namespace PolarionMcp.Tests;

// spec: write-lifecycle
public sealed class LifecycleToolsTests : IDisposable
{
    private const string Read = "2026-09-01T08:00:00.000Z";

    private readonly Harness _h = RequirementFixture.Create();

    public LifecycleToolsTests()
    {
        _h.Polarion.Add("XPR_FW", "XPR-13", "sysReq", "Brake");
        _h.EditProject("POLARION", "XPR_FW", p => p.WriteEnabled = true);
    }

    public void Dispose() => _h.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object New(string title) => new { type = "sysReq", fields = new { title } };

    private Task<(ToolResult Result, JsonNode? Json)> Create(params (string, object)[] args) =>
        _h.Call("polarion_create_requirements", [("project", "XPR_FW"), .. args]);

    private Task<(ToolResult Result, JsonNode? Json)> Delete(params (string, object)[] args) =>
        _h.Call("polarion_delete_requirements", [("project", "XPR_FW"), .. args]);

    [Fact]
    public async Task Single_requirement_is_asked_and_created()
    {
        var (r, json) = await Create(("requirements", new[] { New("Stop distance") }));
        Assert.False(r.IsError, r.Text);
        var id = json!["created"]![0]!["id"]!.GetValue<string>();
        Assert.Equal("Stop distance", _h.Polarion.Items.Single(i => i.Id == id).Title);
        Assert.Equal("Claude Code wants to create 1 requirement in XPR_FW", Assert.Single(_h.Manager.Requests).Title);
        Assert.Equal([id], _h.Records().Single(x => x.Outcome == AuditOutcome.Ok && x.Tool != "rights").ItemIds);
    }

    [Fact]
    public async Task Unknown_type_and_missing_title_are_refused()
    {
        var (a, _) = await Create(("requirements", new[] { new { type = "nope", fields = new { title = "x" } } }));
        Assert.True(a.IsError);
        var (b, _) = await Create(("requirements", new[] { new { type = "sysReq", fields = new { status = "open" } } }));
        Assert.True(b.IsError);
        Assert.Empty(_h.Polarion.Writes);
    }

    [Fact]
    public async Task Several_requirements_need_a_preview_and_undo_deletes_them()
    {
        var reqs = new[] { New("A"), New("B") };
        var (_, preview) = await Create(("requirements", reqs));
        Assert.Empty(_h.Polarion.Writes);
        var (refused, _) = await Create(("requirements", reqs), ("dryRun", false));
        Assert.True(refused.IsError);

        var (r, json) = await Create(("requirements", reqs), ("dryRun", false), ("previewId", preview!["previewId"]!.GetValue<string>()));
        Assert.False(r.IsError, r.Text);
        Assert.Equal(2, json!["created"]!.AsArray().Count);
        var before = _h.Polarion.Items.Count;

        var undo = new UndoService(_h.Store, _h.Clients, new WriteJournal(_h.Paths, _h.Protector), _h.Audit);
        var plan = await undo.PlanAsync(json["jobId"]!.GetValue<string>(), Ct);
        Assert.All(plan.Lines, l => Assert.Equal("delete created requirement", l.What));
        var result = await undo.ExecuteAsync(plan, "Polarion MCP Manager", Ct);
        Assert.Equal(2, result.Undone);
        Assert.Equal(before - 2, _h.Polarion.Items.Count);
    }

    [Fact]
    public async Task Delete_is_asked_and_removes_the_requirement()
    {
        var (r, json) = await Delete(("items", new[] { new { id = "XPR-13", updated = Read } }));
        Assert.False(r.IsError, r.Text);
        Assert.Equal(["XPR-13"], json!["deleted"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.DoesNotContain(_h.Polarion.Items, i => i.Id == "XPR-13");
        Assert.Contains("DELETE", Assert.Single(_h.Manager.Requests).Title);
    }

    [Fact]
    public async Task Delete_skips_a_requirement_changed_since_it_was_read()
    {
        var (_, json) = await Delete(("items", new[] { new { id = "XPR-13", updated = "2026-01-01T00:00:00.000Z" } }));
        Assert.Single(json!["skipped"]!.AsArray());
        Assert.Contains(_h.Polarion.Items, i => i.Id == "XPR-13");
        Assert.Empty(_h.Polarion.Writes);
    }

    [Fact]
    public async Task Delete_of_several_needs_a_preview()
    {
        _h.Polarion.Add("XPR_FW", "XPR-14", "sysReq", "Gear");
        var items = new[] { new { id = "XPR-13", updated = Read }, new { id = "XPR-14", updated = Read } };
        var (refused, _) = await Delete(("items", items), ("dryRun", false));
        Assert.True(refused.IsError);
        var (_, preview) = await Delete(("items", items));
        Assert.Empty(_h.Polarion.Writes);
        var (r, _) = await Delete(("items", items), ("dryRun", false), ("previewId", preview!["previewId"]!.GetValue<string>()));
        Assert.False(r.IsError, r.Text);
        Assert.DoesNotContain(_h.Polarion.Items, i => i.Project == "XPR_FW" && i.Id is "XPR-13" or "XPR-14");
    }
}
