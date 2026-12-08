using System.Text.Json.Nodes;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Core.Tools;

namespace PolarionMcp.Tests;

// spec: requirement-tools, "Response format and budget"
public sealed class ResponseBuilderTests
{
    private static JsonObject Item(string id, int textLength) => new() { ["id"] = id, ["description"] = new string('x', textLength), ["empty"] = "", ["none"] = null };

    [Fact]
    public void Answer_is_compact_with_summary_total_more_and_no_empty_fields()
    {
        var rb = new ResponseBuilder(60_000);
        Assert.True(rb.TryAdd(Item("XPR-1", 10)));
        var text = rb.Build("1 requirement", 1, false);
        Assert.DoesNotContain("\n", text);
        Assert.DoesNotContain("\": ", text);
        var o = JsonNode.Parse(text)!;
        Assert.Equal("1 requirement", o["summary"]!.GetValue<string>());
        Assert.Equal(1, o["total"]!.GetValue<int>());
        Assert.False(o["more"]!.GetValue<bool>());
        Assert.Null(o["items"]![0]!["empty"]);
        Assert.Null(o["items"]![0]!["none"]);
        Assert.Null(o["notes"]);
        Assert.Null(o["remainingIds"]);
    }

    [Fact] // Scenario: Package larger than the budget
    public void Items_that_do_not_fit_are_refused()
    {
        var rb = new ResponseBuilder(10_000);
        var added = Enumerable.Range(1, 200).TakeWhile(i => rb.TryAdd(Item($"XPR-{i}", 1000))).Count();
        Assert.InRange(added, 5, 9);
        var text = rb.Build("x", 200, true, remainingIds: ["XPR-99"]);
        Assert.True(text.Length <= 10_000, text.Length.ToString());
        Assert.Equal("XPR-99", JsonNode.Parse(text)!["remainingIds"]![0]!.GetValue<string>());
    }

    [Fact] // Scenario: Single item larger than the budget
    public void Single_oversized_item_is_cut_with_a_note()
    {
        var rb = new ResponseBuilder(10_000);
        Assert.True(rb.TryAdd(Item("XPR-1", 50_000), "XPR-1"));
        var text = rb.Build("1 requirement", 1, false);
        Assert.True(text.Length <= 10_000, text.Length.ToString());
        var o = JsonNode.Parse(text)!;
        Assert.EndsWith(ResponseBuilder.Truncated, o["items"]![0]!["description"]!.GetValue<string>());
        Assert.Equal("XPR-1: text cut to fit the response budget", o["notes"]![0]!.GetValue<string>());
    }

    [Fact]
    public void Next_cursor_and_notes_are_written_once()
    {
        var rb = new ResponseBuilder(60_000);
        rb.Note("a");
        rb.Note("a");
        var o = JsonNode.Parse(rb.Build("s", 3, true, nextCursor: "abc"))!;
        Assert.Equal("abc", o["nextCursor"]!.GetValue<string>());
        Assert.Single(o["notes"]!.AsArray());
        Assert.Empty(o["items"]!.AsArray()); // items stay even when empty
    }
}

// spec: requirement-tools, "Requirement ID list" (cursor, design D5)
public sealed class CursorTests
{
    [Fact]
    public void Round_trip_returns_the_page()
    {
        var c = Cursor.Create("ids|POLARION/XPR_FW||type:(sysReq)", 7);
        Assert.Matches("^[A-Za-z0-9_-]+$", c);
        Assert.Equal(7, Cursor.Read(c, "ids|POLARION/XPR_FW||type:(sysReq)"));
        Assert.Equal(1, Cursor.Read(null, "anything"));
    }

    [Fact] // Scenario: Cursor of another query
    public void Cursor_of_another_query_is_rejected()
    {
        var c = Cursor.Create("query A", 2);
        var ex = Assert.Throws<ToolArgumentException>(() => Cursor.Read(c, "query B"));
        Assert.Equal("Cursor does not match this query – start again without cursor", ex.Message);
    }

    [Theory]
    [InlineData("not a cursor!")]
    [InlineData("eyJWIjoyfQ")] // {"V":2}
    public void Garbage_cursor_is_rejected(string cursor)
    {
        var ex = Assert.Throws<ToolArgumentException>(() => Cursor.Read(cursor, "q"));
        Assert.Equal(Cursor.Invalid, ex.Message);
    }
}

// spec: requirement-tools, "Reading requirements" (design D9)
public sealed class HtmlTextTests
{
    [Fact] // Scenario: Description as text
    public void Paragraphs_and_lists()
    {
        Assert.Equal("Shall stop\n- within 2 s", HtmlText.ToText("<p>Shall <b>stop</b></p><ul><li>within 2 s</li></ul>"));
    }

    [Fact]
    public void Tables_become_cells_separated_by_bars()
    {
        Assert.Equal("Signal | Limit\nSPEED | 2 s", HtmlText.ToText("<table><tr><th>Signal</th><th>Limit</th></tr><tr><td>SPEED</td><td>2 s</td></tr></table>"));
    }

    [Fact]
    public void Entities_breaks_and_blank_lines()
    {
        Assert.Equal("a < b & c\nnext\nafter gap", HtmlText.ToText("a &lt; b &amp; c<br/>next<p></p><p>&nbsp;</p><p>after gap</p>"));
    }

    [Fact]
    public void Images_and_work_item_links()
    {
        var html = """<p>See <span class="polarion-rte-link" data-type="workItem" data-item-id="XPR-2" data-scope="XPR_FW">XPR-2 - Secret title</span> and <img src="attachment:1.png"/></p>""";
        Assert.Equal("See [XPR-2] and [image]", HtmlText.ToText(html));
    }

    [Fact]
    public void Comments_and_scripts_are_dropped()
    {
        Assert.Equal("text", HtmlText.ToText("<!-- hidden --><script>alert(1)</script><style>p{}</style><p>text</p>"));
        Assert.Equal("", HtmlText.ToText(null));
    }
}

// spec: requirement-types, "Types and roles in schemas"; requirement-tools, "Document list"
public sealed class ToolSchemaTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private JsonObject Schema(string tool) => _h.Executor().VisibleTools().Single(t => t.Tool.Name == tool).Schema;

    [Fact] // Scenario: Two projects
    public async Task Type_enum_is_the_union_and_the_call_checks_the_project()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        _h.EditProject("POLARION", "XPR_FW", p => p.RequirementTypes = ["sysReq"]);
        _h.EditProject("POLARION", "LAB", p => p.RequirementTypes = ["labReq"]);

        var allowed = Schema("polarion_list_requirement_ids")["properties"]!["type"]!["enum"]!.AsArray().Select(v => v!.GetValue<string>());
        Assert.Equal(["labReq", "sysReq"], allowed.Order());

        var r = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("type", "labReq"));
        Assert.True(r.IsError);
        Assert.Equal("Unknown type “labReq” in XPR_FW. Requirement types: sysReq", r.Text);
    }

    [Fact]
    public void Roles_enum_is_the_union_of_link_roles()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var roles = Schema("polarion_get_links")["properties"]!["roles"]!["items"]!["enum"]!.AsArray().Select(v => v!.GetValue<string>());
        Assert.Equal(["depends_on", "parent", "verifies"], roles.Order());
    }

    [Fact]
    public void More_than_100_values_leave_the_enum_out()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.EditProject("POLARION", "XPR_FW", p => p.RequirementTypes = Enumerable.Range(1, 101).Select(i => $"req{i}").ToList());
        var type = Schema("polarion_list_requirement_ids")["properties"]!["type"]!;
        Assert.Null(type["enum"]);
        Assert.Contains("polarion_list_fields", type["description"]!.GetValue<string>());
    }

    [Fact] // Scenario: Instance without document list
    public void Missing_features_remove_tool_and_parameters()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        Assert.NotNull(Schema("polarion_list_requirement_ids")["properties"]!["document"]);
        Assert.NotNull(Schema("polarion_list_requirement_ids")["properties"]!["changedSince"]);

        _h.EditConnection("POLARION", c =>
        {
            c.Detection!.Features[Feature.DocumentList] = FeatureState.No;
            c.Detection.Features[Feature.ChangedSince] = FeatureState.No;
        });
        Assert.DoesNotContain(_h.Executor().VisibleTools(), t => t.Tool.Name == "polarion_list_documents");
        Assert.Null(Schema("polarion_list_requirement_ids")["properties"]!["document"]);
        Assert.Null(Schema("polarion_list_requirement_ids")["properties"]!["changedSince"]);
    }

    [Fact]
    public void Ids_allow_at_most_200_items()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        Assert.Equal(200, Schema("polarion_get_requirements")["properties"]!["ids"]!["maxItems"]!.GetValue<int>());
    }
}

// spec: approval-flow (design D10: approval title from Describe)
public sealed class ApprovalTitleTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task Title_names_the_count_of_requirements()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var settings = new PermissionSettings();
        settings.Global.Groups[ToolGroup.ReadRequirements] = PermissionMode.Ask;
        _h.Permissions.Save(settings);

        var ids = Enumerable.Range(1, 200).Select(i => $"XPR-{i}").ToArray();
        await _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", ids));
        await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"));

        Assert.Equal("Claude Code wants to read 200 requirements in XPR_FW", _h.Manager.Requests[0].Title);
        Assert.Equal("Claude Code wants to list requirement IDs in XPR_FW", _h.Manager.Requests[1].Title);
    }

    [Fact]
    public async Task Bad_arguments_still_give_a_title()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var settings = new PermissionSettings();
        settings.Global.Groups[ToolGroup.ReadRequirements] = PermissionMode.Ask;
        _h.Permissions.Save(settings);

        await _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", 42));
        Assert.Equal("Claude Code wants to read requirements in XPR_FW", _h.Manager.Requests.Single().Title);
    }
}
