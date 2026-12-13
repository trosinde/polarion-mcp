using System.Text.Json.Nodes;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Core.Settings;
using PolarionMcp.Core.Tools;

namespace PolarionMcp.Tests;

/// <summary>Harness with XPR_FW (sysReq, softwareRequirement) and LAB (labReq), and a few work items.</summary>
internal static class RequirementFixture
{
    public static readonly NamedValue[] XprTypes =
        [new("sysReq", "System Requirement"), new("softwareRequirement", "Software Requirement"), new("changeRequest", "Change Request"), new("testcase", "Test Case")];

    public static readonly NamedValue[] Roles = [new("verifies", "verifies"), new("parent", "has parent"), new("relates_to", "relates to")];

    public static Harness Create(params string[] extraProjects)
    {
        var h = new Harness();
        h.AddConnection("POLARION", ["XPR_FW", "LAB", .. extraProjects]);
        h.EditConnection("POLARION", c => c.Detection!.PageSizeLimit = 1000);
        h.EditProject("POLARION", "XPR_FW", p => RequirementMapping.ApplyTypes(p, XprTypes, Roles, DateTimeOffset.UtcNow));
        h.EditProject("POLARION", "LAB", p => RequirementMapping.ApplyTypes(p, [new("labReq", "Lab Requirement")], Roles, DateTimeOffset.UtcNow));
        var f = h.Polarion;
        f.Add("XPR_FW", "XPR-12", "sysReq", "Emergency stop", i =>
        {
            i.Description = "<p>Shall <b>stop</b></p><ul><li>within 2 s</li></ul>";
            i.Custom["priority"] = "high";
            i.Links.Add(("parent", "XPR_FW", "XPR-40"));
        });
        f.Add("XPR_FW", "XPR-40", "softwareRequirement", "Stop handler", i => i.Status = "done");
        f.Add("XPR_FW", "XPR-900", "testcase", "Stop test", i => i.Links.Add(("verifies", "XPR_FW", "XPR-12")));
        f.Add("LAB", "LAB-1", "labReq", "Lab requirement");
        return h;
    }

    public static async Task<(ToolResult Result, JsonNode? Json)> Call(this Harness h, string tool, params (string, object)[] args)
    {
        var r = await h.Executor().ExecuteAsync(tool, Args.Of(args), "Claude Code", TestContext.Current.CancellationToken);
        return (r, r.IsError ? null : JsonNode.Parse(r.Text));
    }

    public static void Budget(this Harness h, int chars) =>
        new SettingsStore(h.Paths).Save(new ServerSettings { ResponseBudgetChars = chars });

    public static List<string> Strings(this JsonNode? node) => node!.AsArray().Select(n => n!.GetValue<string>()).ToList();
}

// spec: requirement-tools, "Response format and budget"
public sealed class ResponseBuilderTests
{
    [Fact]
    public void Answer_is_compact_without_empty_fields()
    {
        var b = new ResponseBuilder(10_000, "items");
        Assert.True(b.TryAdd(new JsonObject { ["id"] = "A", ["empty"] = "", ["none"] = null, ["list"] = new JsonArray() }, "A"));
        var text = b.Build("1 item.", 1, false);
        Assert.Equal("""{"summary":"1 item.","total":1,"more":false,"items":[{"id":"A"}]}""", text);
    }

    [Fact]
    public void Items_beyond_the_budget_are_refused()
    {
        var b = new ResponseBuilder(10_000, "items");
        var added = 0;
        while (b.TryAdd(new JsonObject { ["id"] = $"X-{added}", ["text"] = new string('x', 1000) }, $"X-{added}"))
        {
            added++;
        }

        Assert.InRange(added, 7, 9);
        Assert.True(b.Build("s", added, true).Length <= 10_000);
    }

    [Fact] // Scenario: Single item larger than the budget
    public void Single_item_larger_than_the_budget_is_cut()
    {
        var b = new ResponseBuilder(10_000, "items");
        Assert.True(b.TryAdd(new JsonObject { ["id"] = "XPR-1", ["description"] = new string('d', 50_000), ["title"] = "T" }, "XPR-1"));
        var json = JsonNode.Parse(b.Build("s", 1, false))!;
        var description = json["items"]![0]!["description"]!.GetValue<string>();
        Assert.EndsWith("… [truncated]", description);
        Assert.Equal("T", json["items"]![0]!["title"]!.GetValue<string>());
        Assert.Contains("XPR-1", json["notes"]![0]!.GetValue<string>());
        Assert.True(json.ToJsonString().Length <= 10_000);
    }
}

// design D5
public sealed class CursorTests
{
    [Fact]
    public void Round_trip()
    {
        var hash = Cursor.Hash("ids", "POLARION", "XPR_FW", "open");
        var text = new Cursor(3, 17).Encode(hash);
        Assert.DoesNotContain("XPR_FW", text);
        Assert.Equal(new Cursor(3, 17), Cursor.Decode(text, hash));
        Assert.Equal(new Cursor(1), Cursor.Decode(null, hash));
    }

    [Fact]
    public void Cursor_of_another_query_is_refused()
    {
        var text = new Cursor(2).Encode(Cursor.Hash("ids", "POLARION", "XPR_FW", "open"));
        var ex = Assert.Throws<ToolArgumentException>(() => Cursor.Decode(text, Cursor.Hash("ids", "POLARION", "XPR_FW", "done")));
        Assert.Equal("Cursor does not match this query – start again without cursor", ex.Message);
    }

    [Theory]
    [InlineData("garbage!!")]
    [InlineData("e30")] // {}
    public void Garbage_cursor_is_refused(string text) =>
        Assert.Equal(Cursor.Invalid, Assert.Throws<ToolArgumentException>(() => Cursor.Decode(text, "abc")).Message);
}

// design D9
public sealed class HtmlTextTests
{
    [Fact]
    public void Paragraphs_and_lists() =>
        Assert.Equal("Shall stop\n- within 2 s\n- safely", HtmlText.ToText("<p>Shall <b>stop</b></p><ul><li>within 2 s</li><li>safely</li></ul>"));

    [Fact]
    public void Line_breaks_and_blank_lines() =>
        Assert.Equal("a\nb\n\nc", HtmlText.ToText("a<br/>b<br><br><br>c"));

    [Fact]
    public void Tables() =>
        Assert.Equal("Speed | 2 m/s\nTime | 2 s", HtmlText.ToText("<table><tr><th>Speed</th><td>2 m/s</td></tr><tr><td>Time</td><td>2 s</td></tr></table>"));

    [Fact]
    public void Entities_images_and_work_item_links() =>
        Assert.Equal("A & B < C [image] see [XPR-2]",
            HtmlText.ToText("A &amp; B &lt; C <img src=\"x.png\"/> see <span class=\"polarion-rte-link\" data-type=\"workItem\" data-item-id=\"XPR-2\" data-option-id=\"long\"></span>"));

    [Fact]
    public void Scripts_and_comments_are_dropped() =>
        Assert.Equal("text", HtmlText.ToText("<script>alert(1)</script><!-- note -->text<style>p{}</style>"));
}

// spec: requirement-types, "Types and roles in schemas"
public sealed class ToolSchemaTests : IDisposable
{
    private readonly Harness _h = RequirementFixture.Create();

    public void Dispose() => _h.Dispose();

    private JsonObject Schema(string tool) => _h.Executor().VisibleTools().Single(t => t.Tool.Name == tool).Schema;

    [Fact] // Scenario: Two projects
    public async Task Type_enum_is_the_union_and_the_call_checks_the_project()
    {
        var values = Schema("polarion_list_requirement_ids")["properties"]!["type"]!["enum"].Strings();
        Assert.Equal(["labReq", "softwareRequirement", "sysReq"], values);
        Assert.Equal(["parent", "relates_to", "verifies"], Schema("polarion_get_links")["properties"]!["roles"]!["items"]!["enum"].Strings());

        var (r, _) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("type", "labReq"));
        Assert.True(r.IsError);
        Assert.Equal("Unknown type “labReq” in XPR_FW. Requirement types: sysReq, softwareRequirement", r.Text);
    }

    [Fact]
    public void More_than_100_values_leave_out_the_enum()
    {
        _h.EditProject("POLARION", "LAB", p => p.RequirementTypes = Enumerable.Range(1, 101).Select(i => $"req{i}").ToList());
        var type = Schema("polarion_list_requirement_ids")["properties"]!["type"]!;
        Assert.Null(type["enum"]);
        Assert.Contains("polarion_list_fields", type["description"]!.GetValue<string>());
    }

    [Fact]
    public void Five_read_tools_are_listed_and_history_is_not()
    {
        var names = _h.Executor().VisibleTools().Select(t => t.Tool.Name).ToList();
        Assert.Equal(["polarion_list_projects", "polarion_ping", "polarion_list_documents", "polarion_list_fields", "polarion_list_requirement_ids", "polarion_get_requirements", "polarion_get_links"], names);
    }
}

// spec: approval-flow summary (design D10)
public sealed class ApprovalTitleTests : IDisposable
{
    private readonly Harness _h = RequirementFixture.Create();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task Title_names_the_number_of_requirements()
    {
        var s = new PermissionSettings();
        s.Global.Groups[ToolGroup.ReadRequirements] = PermissionMode.Ask;
        _h.Permissions.Save(s);
        var ids = Enumerable.Range(1, 200).Select(i => $"XPR-{i}").ToArray();
        await _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", ids));
        await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"));
        await _h.Call("polarion_get_links", ("project", "XPR_FW"), ("ids", new[] { "XPR-12" }));
        Assert.Equal(
            ["Claude Code wants to read 200 requirements in XPR_FW", "Claude Code wants to list requirement IDs in XPR_FW", "Claude Code wants to read the links of 1 requirement in XPR_FW"],
            _h.Manager.Requests.Select(r => r.Title));
    }
}

// spec: requirement-tools, "Document list"
public sealed class ListDocumentsTests : IDisposable
{
    private readonly Harness _h = RequirementFixture.Create();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: Documents of a project
    public async Task Documents_with_space_id_and_title()
    {
        _h.Polarion.Documents["XPR_FW"] = [new("Specs", "SRS", "System Requirements", ["XPR-12"]), new("_default", "Notes", "Notes", [])];
        var (r, json) = await _h.Call("polarion_list_documents", ("project", "XPR_FW"));
        Assert.False(r.IsError, r.Text);
        Assert.Equal(2, json!["total"]!.GetValue<int>());
        Assert.False(json["more"]!.GetValue<bool>());
        var docs = json["documents"]!.AsArray();
        Assert.Equal("""{"space":"Specs","id":"SRS","title":"System Requirements"}""", docs[0]!.ToJsonString());
        Assert.Equal("""{"space":"_default","id":"Notes","title":"Notes"}""", docs[1]!.ToJsonString());
    }

    [Fact]
    public async Task Default_space_only_when_spaces_are_not_listed()
    {
        _h.EditConnection("POLARION", c => c.Detection!.DocumentListScope = "default-space");
        _h.Polarion.Documents["XPR_FW"] = [new("_default", "Notes", "Notes", [])];
        var (_, json) = await _h.Call("polarion_list_documents", ("project", "XPR_FW"));
        Assert.Equal(1, json!["total"]!.GetValue<int>());
        Assert.DoesNotContain(_h.Polarion.Paths(), p => p.Contains("/XPR_FW/documents", StringComparison.Ordinal));
    }

    [Fact] // Contract finding: the specification lists a project's documents with /projects/{id}/documents, not by spaces
    public async Task Documents_of_every_space_come_from_the_project_document_list()
    {
        _h.Polarion.Documents["XPR_FW"] = [new("Specs", "SRS", "System Requirements", []), new("Archive", "Old", "Old", [])];
        var (_, json) = await _h.Call("polarion_list_documents", ("project", "XPR_FW"));
        Assert.Equal(["Archive", "Specs"], json!["documents"]!.AsArray().Select(d => d!["space"]!.GetValue<string>()));
        Assert.Contains(_h.Polarion.Paths(), p => p.Contains("/projects/XPR_FW/documents?", StringComparison.Ordinal));
        Assert.DoesNotContain(_h.Polarion.Paths(), p => p.Contains("/spaces?", StringComparison.Ordinal) || p.EndsWith("/spaces", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Default_space_when_the_project_document_list_answers_404()
    {
        _h.Polarion.Documents["XPR_FW"] = [new("_default", "Notes", "Notes", [])];
        _h.Polarion.Override("/projects/XPR_FW/documents?", System.Net.HttpStatusCode.NotFound, """{"errors":[{"status":"404"}]}""");
        var (r, json) = await _h.Call("polarion_list_documents", ("project", "XPR_FW"));
        Assert.False(r.IsError, r.Text);
        Assert.Equal("Notes", json!["documents"]![0]!["id"]!.GetValue<string>());
    }
}

// spec: requirement-tools, "Field list"
public sealed class ListFieldsTests : IDisposable
{
    private readonly Harness _h = RequirementFixture.Create();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: Instance with fields metadata
    public async Task Fields_from_metadata_with_required_and_values()
    {
        _h.Polarion.FieldsMetadata = true;
        _h.EditConnection("POLARION", c => { c.Detection!.Features[Feature.FieldsMetadata] = FeatureState.Yes; c.Detection.FieldsMetadataScope = "project"; });
        _h.Polarion.Options["asil"] = [("a", "ASIL A"), ("b", "ASIL B")];
        var (r, json) = await _h.Call("polarion_list_fields", ("project", "XPR_FW"));
        Assert.False(r.IsError, r.Text);
        Assert.Equal("fields metadata", json!["source"]!.GetValue<string>());
        Assert.Equal("sysReq", json["type"]!.GetValue<string>());
        var fields = json["fields"]!.AsArray();
        var title = fields.Single(f => f!["id"]!.GetValue<string>() == "title")!;
        Assert.Equal("yes", title["required"]!.GetValue<string>());
        Assert.Equal("standard", title["kind"]!.GetValue<string>());
        var asil = fields.Single(f => f!["id"]!.GetValue<string>() == "asil")!;
        Assert.Equal("custom", asil["kind"]!.GetValue<string>());
        Assert.Equal("no", asil["required"]!.GetValue<string>());
        Assert.Equal("a", asil["allowedValues"]![0]!["id"]!.GetValue<string>());
        Assert.Equal(["sysReq", "softwareRequirement"], json["requirementTypes"].Strings());
        Assert.Equal("verifies", json["linkRoles"]![0]!["id"]!.GetValue<string>());
    }

    [Fact] // Contract finding: the specification sends the metadata as a map from field ID to label and type
    public async Task Fields_from_metadata_in_the_shape_of_the_specification()
    {
        _h.EditConnection("POLARION", c => { c.Detection!.Features[Feature.FieldsMetadata] = FeatureState.Yes; c.Detection.FieldsMetadataScope = "project"; });
        _h.Polarion.Override("/actions/getFieldsMetadata", System.Net.HttpStatusCode.OK, """
            {"data":{"type":"fieldsmetadata","attributes":{
              "title":{"label":"Title","type":{"kind":"string"}},
              "status":{"label":"Status","type":{"kind":"enum","enumName":"status"}},
              "asil":{"label":"ASIL","type":{"kind":"enum","enumName":"asil"}},
              "reviewNote":{"label":"Review note","type":{"kind":"text-html"}}},
             "relationships":{"author":{"label":"Author","type":{"kind":"relationship","targetResourceTypes":["users"]}}}}}
            """);
        var (r, json) = await _h.Call("polarion_list_fields", ("project", "XPR_FW"));
        Assert.False(r.IsError, r.Text);
        Assert.Equal("fields metadata", json!["source"]!.GetValue<string>());
        var fields = json["fields"]!.AsArray().ToDictionary(f => f!["id"]!.GetValue<string>(), f => f!);
        Assert.Equal(["asil", "author", "reviewNote", "status", "title"], fields.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("standard", fields["title"]["kind"]!.GetValue<string>());
        Assert.Equal("custom", fields["asil"]["kind"]!.GetValue<string>());
        Assert.Equal("Review note", fields["reviewNote"]["name"]!.GetValue<string>());
        Assert.Equal("text/html", fields["reviewNote"]["type"]!.GetValue<string>());
        Assert.Equal("?", fields["title"]["required"]!.GetValue<string>());
    }

    [Fact] // Scenario: Instance without fields metadata
    public async Task Fields_from_a_sample_with_required_unknown()
    {
        _h.EditConnection("POLARION", c => c.Detection!.Features[Feature.FieldsMetadata] = FeatureState.No);
        var (r, json) = await _h.Call("polarion_list_fields", ("project", "XPR_FW"), ("type", "sysReq"));
        Assert.False(r.IsError, r.Text);
        Assert.Equal("sample of 1 requirements", json!["source"]!.GetValue<string>());
        var fields = json["fields"]!.AsArray();
        Assert.All(fields, f => Assert.Equal("?", f!["required"]!.GetValue<string>()));
        var status = fields.Single(f => f!["id"]!.GetValue<string>() == "status")!;
        Assert.Equal(["open", "done"], status["allowedValues"]!.AsArray().Select(v => v!["id"]!.GetValue<string>()));
        var description = fields.Single(f => f!["id"]!.GetValue<string>() == "description")!;
        Assert.Equal("text/html", description["type"]!.GetValue<string>());
        var priority = fields.Single(f => f!["id"]!.GetValue<string>() == "priority")!;
        Assert.Equal("standard", priority["kind"]!.GetValue<string>());
        Assert.Contains("sample of 1 requirements", json["summary"]!.GetValue<string>());
    }

    [Fact]
    public async Task Type_must_be_a_requirement_type()
    {
        var (r, _) = await _h.Call("polarion_list_fields", ("project", "XPR_FW"), ("type", "testcase"));
        Assert.Equal("Unknown type “testcase” in XPR_FW. Requirement types: sysReq, softwareRequirement", r.Text);
    }
}

// spec: requirement-tools, "Requirement ID list"
public sealed class ListRequirementIdsTests : IDisposable
{
    private readonly Harness _h = RequirementFixture.Create();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: First and next page
    public async Task Ids_are_paged_with_a_cursor()
    {
        _h.Polarion.Items.Clear();
        for (var i = 1; i <= 2500; i++)
        {
            _h.Polarion.Add("XPR_FW", $"XPR-{i}", i % 2 == 0 ? "sysReq" : "softwareRequirement", "t");
        }

        _h.Polarion.Add("XPR_FW", "XPR-9999", "testcase", "not counted");
        var (r1, first) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"));
        Assert.False(r1.IsError, r1.Text);
        Assert.Equal(2500, first!["total"]!.GetValue<int>());
        Assert.True(first["more"]!.GetValue<bool>());
        var ids1 = first["ids"].Strings();
        Assert.Equal(1000, ids1.Count);
        Assert.Equal("XPR-1", ids1[0]);
        Assert.DoesNotContain(_h.Polarion.Paths(), p => p.Contains("title", StringComparison.Ordinal)); // IDs only

        var (_, second) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("cursor", first["nextCursor"]!.GetValue<string>()));
        Assert.Equal("XPR-1001", second!["ids"].Strings()[0]);
        var (_, third) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("cursor", second["nextCursor"]!.GetValue<string>()));
        Assert.Equal(500, third!["ids"].Strings().Count);
        Assert.False(third["more"]!.GetValue<bool>());
        Assert.Null(third["nextCursor"]);
        Assert.DoesNotContain("XPR-9999", r1.Text + third.ToJsonString());
    }

    [Fact]
    public async Task Small_budget_stops_inside_a_page_and_continues_there()
    {
        _h.Budget(10_000);
        _h.Polarion.Items.Clear();
        for (var i = 1; i <= 1500; i++)
        {
            _h.Polarion.Add("XPR_FW", $"XPR-{i:00000}", "sysReq", "t");
        }

        var all = new List<string>();
        string? cursor = null;
        for (var call = 0; call < 20; call++)
        {
            var (r, json) = cursor is null
                ? await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"))
                : await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("cursor", cursor));
            Assert.True(r.Text.Length <= 10_000);
            all.AddRange(json!["ids"].Strings());
            cursor = json["nextCursor"]?.GetValue<string>();
            if (cursor is null)
            {
                break;
            }
        }

        Assert.Equal(Enumerable.Range(1, 1500).Select(i => $"XPR-{i:00000}"), all);
    }

    [Fact] // Scenario: Changed since
    public async Task Changed_since_uses_the_closed_range()
    {
        _h.Polarion.Items.Single(i => i.Id == "XPR-12").Updated = new DateTimeOffset(2026, 10, 1, 7, 0, 0, TimeSpan.Zero);
        var (r, json) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("changedSince", "2026-10-01"));
        Assert.False(r.IsError, r.Text);
        Assert.Equal(["XPR-12"], json!["ids"].Strings());
        Assert.Contains(_h.Polarion.Paths(), p => p.Contains("updated:[20261001 TO 30000101]", StringComparison.Ordinal));

        var (bad, _) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("changedSince", "1.10.2026"));
        Assert.Contains("yyyy-mm-dd", bad.Text);
    }

    [Fact]
    public async Task Filters_combine_with_and()
    {
        var (_, json) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("status", new[] { "done" }));
        Assert.Equal(["XPR-40"], json!["ids"].Strings());
        var (_, byType) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("type", "sysReq"), ("query", "title:Emergency"));
        Assert.Contains(_h.Polarion.Paths(), p => p.Contains("type:(sysReq) AND (title:Emergency)", StringComparison.Ordinal));
        Assert.NotNull(byType);
    }

    [Fact] // Scenario: Cursor of another query
    public async Task Cursor_with_other_filters_is_refused()
    {
        _h.Budget(10_000);
        for (var i = 1; i <= 1500; i++)
        {
            _h.Polarion.Add("XPR_FW", $"XPR-{i + 1000}", "sysReq", "t");
        }

        var (_, first) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("status", new[] { "open" }));
        var cursor = first!["nextCursor"]!.GetValue<string>();
        var (r, _) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("status", new[] { "done" }), ("cursor", cursor));
        Assert.True(r.IsError);
        Assert.Equal("Cursor does not match this query – start again without cursor", r.Text);
    }

    [Fact]
    public async Task Document_order_follows_the_parts_and_only_requirements_stay()
    {
        _h.Polarion.Documents["XPR_FW"] = [new("Specs", "SRS", "System Requirements", ["XPR-900", "XPR-40", "XPR-12"])];
        var (r, json) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("document", "Specs/SRS"));
        Assert.False(r.IsError, r.Text);
        Assert.Equal(["XPR-40", "XPR-12"], json!["ids"].Strings());
        Assert.Equal(2, json["total"]!.GetValue<int>());
        Assert.Contains(_h.Polarion.Paths(), p => p.Contains("/parts?", StringComparison.Ordinal) && Uri.UnescapeDataString(p).Contains("fields[document_parts]=@all", StringComparison.Ordinal));

        var (missing, _) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("document", "Specs/NOPE"));
        Assert.StartsWith("Unknown document “Specs/NOPE” in XPR_FW", missing.Text);
    }

    private void SeedOutline()
    {
        foreach (var id in new[] { "XPR-1", "XPR-2", "XPR-3", "XPR-4" })
        {
            _h.Polarion.Add("XPR_FW", id, "sysReq", "t");
        }

        _h.Polarion.Documents["XPR_FW"] =
            [new("Specs", "SRS", "SRS", ["#1 Intro", "#2 Scope", "XPR-3", "#2 Empty", "#1 Design", "#2 Parts", "XPR-1", "XPR-3", "XPR-2", "#1 Appendix", "#2 Notes", "XPR-4"])];
    }

    [Fact] // Scenario: Outline
    public async Task Outline_headings_come_before_their_ids_and_empty_chapters_are_left_out()
    {
        SeedOutline();
        var (r, json) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("document", "Specs/SRS"), ("outline", true), ("status", new[] { "open" }));
        Assert.False(r.IsError, r.Text);
        Assert.Equal(4, json!["total"]!.GetValue<int>());
        Assert.Equal(
            ["Intro/1", "Scope/2", "XPR-3", "Design/1", "Parts/2", "XPR-1", "XPR-2", "Appendix/1", "Notes/2", "XPR-4"],
            json["ids"]!.AsArray().Select(n => n is JsonObject o ? $"{o["heading"]}/{o["level"]}" : n!.GetValue<string>()));
    }

    [Fact]
    public async Task Outline_paging_starts_each_page_with_its_open_chapters()
    {
        SeedOutline();
        _h.Budget(10_000);
        _h.EditConnection("POLARION", c => c.Detection!.PageSizeLimit = 2);
        var (_, first) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("document", "Specs/SRS"), ("outline", true));
        Assert.Equal(["Intro/1", "Scope/2", "XPR-3", "Design/1", "Parts/2", "XPR-1"], Flatten(first));
        var (_, second) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("document", "Specs/SRS"), ("outline", true), ("cursor", first!["nextCursor"]!.GetValue<string>()));
        Assert.Equal(["Design/1", "Parts/2", "XPR-2", "Appendix/1", "Notes/2", "XPR-4"], Flatten(second));
        Assert.False(second!["more"]!.GetValue<bool>());

        var (r, _) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("document", "Specs/SRS"), ("cursor", first["nextCursor"]!.GetValue<string>()));
        Assert.Equal("Cursor does not match this query – start again without cursor", r.Text);

        static IEnumerable<string> Flatten(JsonNode? json) =>
            json!["ids"]!.AsArray().Select(n => n is JsonObject o ? $"{o["heading"]}/{o["level"]}" : n!.GetValue<string>());
    }

    [Fact] // Scenario: Outline without document
    public async Task Outline_needs_a_document()
    {
        var (r, _) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("outline", true));
        Assert.True(r.IsError);
        Assert.Equal("outline needs document", r.Text);
    }

    [Fact] // Scenario: Requirements only – no mapping
    public async Task Without_mapping_the_tool_says_how_to_set_it()
    {
        _h.EditProject("POLARION", "XPR_FW", p => { p.RequirementTypes = []; p.RequirementTypesSource = MappingSource.Manual; });
        var (r, _) = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"));
        Assert.Equal("No requirement types set for XPR_FW. Work item types: sysReq, softwareRequirement, changeRequest, testcase. Set them with: polarion-mcp project types POLARION/XPR_FW --set <types>", r.Text);
        Assert.Empty(_h.Polarion.Requests);
    }
}

// spec: requirement-tools, "Reading requirements" and "Requirements only"
public sealed class GetRequirementsTests : IDisposable
{
    private readonly Harness _h = RequirementFixture.Create();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: Chosen fields
    public async Task Only_the_chosen_fields_without_empty_ones()
    {
        var (r, json) = await _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", new[] { "XPR-12", "XPR-40" }), ("fields", new[] { "status", "priority" }));
        Assert.False(r.IsError, r.Text);
        var items = json!["requirements"]!.AsArray();
        Assert.Equal("""{"id":"XPR-12","status":"open","priority":"high"}""", items[0]!.ToJsonString());
        Assert.Equal("""{"id":"XPR-40","status":"done"}""", items[1]!.ToJsonString());
        Assert.Equal(2, json["total"]!.GetValue<int>());
        Assert.False(json["more"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Default_fields_and_all()
    {
        var (_, json) = await _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", new[] { "XPR-12" }));
        var item = json!["requirements"]![0]!.AsObject();
        Assert.Equal(["id", "title", "type", "status", "updated"], item.Select(kv => kv.Key));

        var (_, all) = await _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", new[] { "XPR-12" }), ("fields", new[] { "all" }));
        var full = all!["requirements"]![0]!;
        Assert.Equal("mmuster", full["author"]!.GetValue<string>());
        Assert.Equal("high", full["priority"]!.GetValue<string>());
        Assert.NotNull(full["description"]);
    }

    [Fact] // Scenario: Unknown field
    public async Task Unknown_field_lists_the_valid_ones_and_reads_nothing()
    {
        var (r, _) = await _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", new[] { "XPR-12" }), ("fields", new[] { "colour" }));
        Assert.True(r.IsError);
        Assert.StartsWith("Unknown field “colour”. Fields: ", r.Text);
        Assert.Contains("priority", r.Text);
        Assert.DoesNotContain(_h.Polarion.Paths(), p => p.Contains("id:(", StringComparison.Ordinal));
    }

    [Fact] // Scenario: Too many IDs
    public async Task More_than_200_ids_fail()
    {
        var (r, _) = await _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", Enumerable.Range(1, 201).Select(i => $"XPR-{i}").ToArray()));
        Assert.Equal("At most 200 IDs per call", r.Text);
        Assert.Empty(_h.Polarion.Requests);
    }

    [Fact] // Scenario: Description as text
    public async Task Description_comes_as_plain_text()
    {
        var (_, json) = await _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", new[] { "XPR-12" }), ("fields", new[] { "description" }));
        var text = json!["requirements"]![0]!["description"]!.GetValue<string>();
        Assert.Contains("Shall stop", text);
        Assert.Contains("- within 2 s", text);
        Assert.DoesNotContain("<", text);
    }

    [Fact] // Scenario: Instance without bulk read
    public async Task Without_bulk_read_one_by_one_with_the_same_answer()
    {
        var args = new (string, object)[] { ("project", "XPR_FW"), ("ids", new[] { "XPR-12", "XPR-40", "XPR-900", "XPR-404" }), ("fields", new[] { "title", "status" }) };
        var (_, bulk) = await _h.Call("polarion_get_requirements", args);

        _h.Polarion.RefuseBulk = true;
        _h.Polarion.Delay = TimeSpan.FromMilliseconds(20);
        _h.EditConnection("POLARION", c => c.Detection!.Features[Feature.BulkRead] = FeatureState.No);
        _h.Polarion.Requests.Clear();
        var (r, single) = await _h.Call("polarion_get_requirements", args);
        Assert.False(r.IsError, r.Text);
        Assert.Equal(bulk!.ToJsonString(), single!.ToJsonString());
        Assert.InRange(_h.Polarion.PeakParallel, 1, 4);
        Assert.DoesNotContain(_h.Polarion.Paths(), p => p.Contains("id:(", StringComparison.Ordinal));
    }

    [Fact] // Scenario: Test case ID asked as requirement
    public async Task Non_requirements_and_missing_ids_are_named_in_notes()
    {
        var (_, json) = await _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", new[] { "XPR-12", "XPR-900", "XPR-404" }));
        Assert.Equal(["XPR-12"], json!["requirements"]!.AsArray().Select(i => i!["id"]!.GetValue<string>()));
        Assert.Equal(["XPR-900: not a requirement", "XPR-404: not found"], json["notes"].Strings());
    }

    [Fact] // Scenario: Package larger than the budget
    public async Task Package_larger_than_the_budget_returns_remaining_ids()
    {
        _h.Polarion.Items.Clear();
        var ids = Enumerable.Range(1, 200).Select(i => $"XPR-{i}").ToArray();
        foreach (var id in ids)
        {
            _h.Polarion.Add("XPR_FW", id, "sysReq", "t", i => i.Description = "<p>" + new string('x', 1000) + "</p>");
        }

        var (r, json) = await _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", ids), ("fields", new[] { "description" }));
        Assert.True(r.Text.Length <= 60_000);
        var got = json!["requirements"]!.AsArray().Select(i => i!["id"]!.GetValue<string>()).ToList();
        var rest = json["remainingIds"].Strings();
        Assert.True(json["more"]!.GetValue<bool>());
        Assert.InRange(got.Count, 40, 60);
        Assert.Equal(ids, got.Concat(rest));
    }

    [Fact] // Scenario: Single item larger than the budget
    public async Task Single_description_larger_than_the_budget_is_cut()
    {
        _h.Polarion.Items.Single(i => i.Id == "XPR-12").Description = "<p>" + new string('y', 70_000) + "</p>";
        var (r, json) = await _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", new[] { "XPR-12", "XPR-40" }), ("fields", new[] { "description" }));
        Assert.True(r.Text.Length <= 60_000);
        Assert.EndsWith("… [truncated]", json!["requirements"]![0]!["description"]!.GetValue<string>());
        Assert.Contains(json["notes"].Strings(), n => n.StartsWith("XPR-12", StringComparison.Ordinal));
        Assert.Equal(["XPR-40"], json["remainingIds"].Strings());
    }
}

// spec: requirement-tools, "Links"
public sealed class GetLinksTests : IDisposable
{
    private readonly Harness _h = RequirementFixture.Create("SEC");

    public void Dispose() => _h.Dispose();

    private static JsonArray Links(JsonNode json, string id) =>
        json["requirements"]!.AsArray().Single(i => i!["id"]!.GetValue<string>() == id)!["links"]!.AsArray();

    [Fact] // Scenario: Requirement linked to a test case
    public async Task Outgoing_and_incoming_links_with_type_and_title()
    {
        var (r, json) = await _h.Call("polarion_get_links", ("project", "XPR_FW"), ("ids", new[] { "XPR-12" }));
        Assert.False(r.IsError, r.Text);
        var links = Links(json!, "XPR-12");
        Assert.Contains(links, l => l!.ToJsonString() == """{"role":"parent","direction":"out","id":"XPR-40","type":"softwareRequirement","title":"Stop handler"}""");
        Assert.Contains(links, l => l!.ToJsonString() == """{"role":"verifies","direction":"in","id":"XPR-900","type":"testcase","title":"Stop test"}""");
    }

    [Fact]
    public async Task Roles_and_direction_filter()
    {
        var (_, json) = await _h.Call("polarion_get_links", ("project", "XPR_FW"), ("ids", new[] { "XPR-12" }), ("direction", "in"));
        Assert.Equal(["XPR-900"], Links(json!, "XPR-12").Select(l => l!["id"]!.GetValue<string>()));
        var (_, byRole) = await _h.Call("polarion_get_links", ("project", "XPR_FW"), ("ids", new[] { "XPR-12" }), ("roles", new[] { "parent" }));
        Assert.Equal(["XPR-40"], Links(byRole!, "XPR-12").Select(l => l!["id"]!.GetValue<string>()));
        var (bad, _) = await _h.Call("polarion_get_links", ("project", "XPR_FW"), ("ids", new[] { "XPR-12" }), ("roles", new[] { "blocks" }));
        Assert.Equal("Unknown role “blocks” in XPR_FW. Link roles: verifies, parent, relates_to", bad.Text);
    }

    [Fact] // Scenario: Target without read access
    public async Task Targets_without_read_access_are_left_out_and_counted()
    {
        var item = _h.Polarion.Items.Single(i => i.Id == "XPR-12");
        item.Links.AddRange([("relates_to", "SEC", "SEC-1"), ("relates_to", "SEC", "SEC-2"), ("relates_to", "SEC", "SEC-3"), ("relates_to", "HIDDEN", "H-1"), ("relates_to", "LAB", "LAB-1")]);
        _h.Polarion.Forbidden.Add("SEC");
        _h.EditProject("POLARION", "LAB", p => p.Visible = false);
        var (r, json) = await _h.Call("polarion_get_links", ("project", "XPR_FW"), ("ids", new[] { "XPR-12" }), ("direction", "out"));
        Assert.False(r.IsError, r.Text);
        Assert.Equal(["XPR-40"], Links(json!, "XPR-12").Select(l => l!["id"]!.GetValue<string>()));
        Assert.Equal(["HIDDEN: no read access – 1 link left out", "LAB: no read access – 1 link left out", "SEC: no read access – 3 links left out"], json!["notes"].Strings());
        Assert.DoesNotContain("Lab requirement", r.Text);
    }

    [Fact]
    public async Task Readable_target_in_another_project_names_the_project()
    {
        _h.Polarion.Items.Single(i => i.Id == "XPR-12").Links.Add(("relates_to", "LAB", "LAB-1"));
        var (_, json) = await _h.Call("polarion_get_links", ("project", "XPR_FW"), ("ids", new[] { "XPR-12" }), ("direction", "out"));
        Assert.Contains(Links(json!, "XPR-12"), l => l!.ToJsonString() == """{"role":"relates_to","direction":"out","id":"LAB-1","project":"LAB","type":"labReq","title":"Lab requirement"}""");
    }

    [Fact] // Scenario: Incoming links not supported
    public async Task Rejected_incoming_query_keeps_the_outgoing_links()
    {
        _h.Polarion.RefuseIncoming = true;
        var (r, json) = await _h.Call("polarion_get_links", ("project", "XPR_FW"), ("ids", new[] { "XPR-12" }));
        Assert.False(r.IsError, r.Text);
        Assert.Equal(["XPR-40"], Links(json!, "XPR-12").Select(l => l!["id"]!.GetValue<string>()));
        Assert.Contains("incoming links not supported by this instance", json!["notes"].Strings());
    }

    [Fact]
    public async Task Without_bulk_read_the_links_come_from_the_link_list()
    {
        _h.Polarion.RefuseBulk = true;
        _h.EditConnection("POLARION", c => c.Detection!.Features[Feature.BulkRead] = FeatureState.No);
        var (r, json) = await _h.Call("polarion_get_links", ("project", "XPR_FW"), ("ids", new[] { "XPR-12", "XPR-900" }), ("direction", "out"));
        Assert.False(r.IsError, r.Text);
        Assert.Equal(["XPR-40"], Links(json!, "XPR-12").Select(l => l!["id"]!.GetValue<string>()));
        Assert.Contains("XPR-900: not a requirement", json!["notes"].Strings());
    }
}

// spec: requirement-tools, "Read tools send only GET"
public sealed class ReadToolGuardTests : IDisposable
{
    private readonly Harness _h = RequirementFixture.Create();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: All read tools against the fake
    public async Task Every_request_of_every_read_tool_is_get()
    {
        _h.Polarion.Documents["XPR_FW"] = [new("Specs", "SRS", "System Requirements", ["XPR-12"])];
        _h.Polarion.FieldsMetadata = true;
        var calls = new (string Tool, (string, object)[] Args)[]
        {
            ("polarion_list_documents", [("project", "XPR_FW")]),
            ("polarion_list_fields", [("project", "XPR_FW"), ("type", "sysReq")]),
            ("polarion_list_requirement_ids", [("project", "XPR_FW"), ("type", "sysReq"), ("status", new[] { "open" }), ("query", "title:Emergency"), ("changedSince", "2026-01-01"), ("document", "Specs/SRS")]),
            ("polarion_get_requirements", [("project", "XPR_FW"), ("ids", new[] { "XPR-12", "XPR-900" }), ("fields", new[] { "all" })]),
            ("polarion_get_requirements", [("project", "XPR_FW"), ("ids", new[] { "XPR-12" }), ("fields", new[] { "status" })]),
            ("polarion_get_links", [("project", "XPR_FW"), ("ids", new[] { "XPR-12" }), ("roles", new[] { "parent", "verifies" }), ("direction", "both")]),
        };
        foreach (var (tool, args) in calls)
        {
            var (r, _) = await _h.Call(tool, args);
            Assert.False(r.IsError, $"{tool}: {r.Text}");
        }

        Assert.True(_h.Observer.Requests.Count >= calls.Length);
        Assert.All(_h.Observer.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
        Assert.All(_h.Polarion.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }
}
