using System.Text.Json.Nodes;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Settings;
using PolarionMcp.Core.Tools;

namespace PolarionMcp.Tests;

internal static class Answer
{
    public static JsonNode Of(ToolResult r)
    {
        Assert.False(r.IsError, r.Text);
        return JsonNode.Parse(r.Text)!;
    }

    public static List<string> Strings(JsonNode? array) => array?.AsArray().Select(v => v!.GetValue<string>()).ToList() ?? [];

    public static List<string> Notes(JsonNode answer) => Strings(answer["notes"]);
}

// spec: requirement-tools, "Document list"
public sealed class ListDocumentsTests : IDisposable
{
    private readonly Harness _h = new();

    public ListDocumentsTests() => _h.AddConnection("POLARION", "XPR_FW");

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: Documents of a project
    public async Task Documents_are_listed_with_space_id_and_title()
    {
        _h.Polarion.Spaces["Design"] = [("ARCH", "Architecture", []), ("IF", "Interfaces", [])];
        var a = Answer.Of(await _h.Call("polarion_list_documents", ("project", "XPR_FW")));
        Assert.Equal(3, a["total"]!.GetValue<int>());
        Assert.False(a["more"]!.GetValue<bool>());
        var first = a["items"]![0]!;
        Assert.Equal("Design", first["space"]!.GetValue<string>());
        Assert.Equal("ARCH", first["id"]!.GetValue<string>());
        Assert.Equal("Architecture", first["title"]!.GetValue<string>());
        Assert.Contains("3 documents in XPR_FW", a["summary"]!.GetValue<string>());
    }

    [Fact]
    public async Task Long_document_list_pages_with_a_cursor()
    {
        new SettingsStore(_h.Paths, TextWriter.Null).Save(new ServerSettings { ResponseBudgetChars = 10_000 });
        _h.Polarion.Spaces["Big"] = Enumerable.Range(1, 300).Select(i => ($"DOC{i:000}", $"Document number {i} with a longer title", new List<string>())).ToList();
        var first = Answer.Of(await _h.Call("polarion_list_documents", ("project", "XPR_FW")));
        Assert.True(first["more"]!.GetValue<bool>());
        var shown = first["items"]!.AsArray().Count;
        var second = Answer.Of(await _h.Call("polarion_list_documents", ("project", "XPR_FW"), ("cursor", first["nextCursor"]!.GetValue<string>())));
        var firstIds = first["items"]!.AsArray().Select(i => i!["id"]!.GetValue<string>()).ToList();
        var secondIds = second["items"]!.AsArray().Select(i => i!["id"]!.GetValue<string>()).ToList();
        Assert.Empty(firstIds.Intersect(secondIds));
        Assert.Equal($"DOC{shown + 1:000}", secondIds[0]);
    }
}

// spec: requirement-tools, "Field list"
public sealed class ListFieldsTests : IDisposable
{
    private readonly Harness _h = new();

    public ListFieldsTests() => _h.AddConnection("POLARION", "XPR_FW");

    public void Dispose() => _h.Dispose();

    private static JsonNode Field(JsonNode a, string id) => a["items"]!.AsArray().Single(f => f!["id"]!.GetValue<string>() == id)!;

    [Fact] // Scenario: Instance with fields metadata
    public async Task Metadata_gives_required_yes_no_and_the_source()
    {
        _h.Polarion.FieldsMetadataAvailable = true;
        _h.EditConnection("POLARION", c =>
        {
            c.Detection!.Features[Feature.FieldsMetadata] = FeatureState.Yes;
            c.Detection.FieldsMetadataScope = "global";
        });
        var a = Answer.Of(await _h.Call("polarion_list_fields", ("project", "XPR_FW")));
        Assert.Equal("fields metadata", a["source"]!.GetValue<string>());
        Assert.Equal("yes", Field(a, "title")["required"]!.GetValue<string>());
        Assert.Equal("no", Field(a, "asil")["required"]!.GetValue<string>());
        Assert.True(Field(a, "priority")["custom"]!.GetValue<bool>());
        Assert.Equal(["high", "low"], Field(a, "priority")["allowedValues"]!.AsArray().Select(v => v!["id"]!.GetValue<string>()));
        Assert.Contains("ASIL (sysReq)", Field(a, "asil")["name"]!.GetValue<string>()); // asked for the first requirement type
    }

    [Fact] // Scenario: Instance without fields metadata
    public async Task Sample_gives_required_unknown_and_names_the_sample()
    {
        _h.EditConnection("POLARION", c => c.Detection!.Features[Feature.FieldsMetadata] = FeatureState.No);
        _h.Polarion.Item("XPR-1").Fields["priority"] = "high";
        _h.Polarion.Item("XPR-1").Fields["asilLevel"] = "B";
        var a = Answer.Of(await _h.Call("polarion_list_fields", ("project", "XPR_FW")));

        Assert.Equal("sample of 2 requirements", a["source"]!.GetValue<string>());
        Assert.All(a["items"]!.AsArray(), f => Assert.Equal("?", f!["required"]!.GetValue<string>()));
        Assert.False(Field(a, "status")["custom"]!.GetValue<bool>());
        Assert.Equal("enum", Field(a, "status")["dataType"]!.GetValue<string>());
        Assert.Equal(["open", "done"], Field(a, "status")["allowedValues"]!.AsArray().Select(v => v!["id"]!.GetValue<string>()));
        Assert.Equal("enum", Field(a, "priority")["dataType"]!.GetValue<string>());  // options answered
        Assert.Equal("string", Field(a, "asilLevel")["dataType"]!.GetValue<string>()); // no options: plain string
        Assert.True(Field(a, "asilLevel")["custom"]!.GetValue<bool>());
        Assert.Equal("text", Field(a, "description")["dataType"]!.GetValue<string>());
        Assert.Contains("sample of 2 requirements", a["summary"]!.GetValue<string>());
    }

    [Fact]
    public async Task Answer_holds_requirement_types_and_link_roles()
    {
        var a = Answer.Of(await _h.Call("polarion_list_fields", ("project", "XPR_FW"), ("type", "softwareRequirement")));
        Assert.Equal("softwareRequirement", a["type"]!.GetValue<string>());
        Assert.Equal(["sysReq", "softwareRequirement"], a["requirementTypes"]!.AsArray().Select(t => t!["id"]!.GetValue<string>()));
        Assert.Equal("System Requirement", a["requirementTypes"]![0]!["name"]!.GetValue<string>());
        Assert.Equal(["verifies", "parent", "depends_on"], a["linkRoles"]!.AsArray().Select(t => t!["id"]!.GetValue<string>()));
    }
}

// spec: requirement-tools, "Requirement ID list"
public sealed class ListRequirementIdsTests : IDisposable
{
    private readonly Harness _h = new();

    public ListRequirementIdsTests() => _h.AddConnection("POLARION", "XPR_FW");

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: First and next page
    public async Task Ids_page_with_total_and_cursor()
    {
        _h.Polarion.WorkItems.Clear();
        _h.Polarion.WorkItems.AddRange(Enumerable.Range(1, 2500).Select(i => $"XPR-{i}"));
        _h.EditConnection("POLARION", c => c.Detection!.PageSizeLimit = 1000);
        var first = Answer.Of(await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW")));
        var page1 = Answer.Strings(first["items"]);
        Assert.Equal(2500, first["total"]!.GetValue<int>());
        Assert.True(first["more"]!.GetValue<bool>());
        Assert.Equal("XPR-1", page1[0]);
        Assert.Equal(1000, page1.Count); // page size: the smaller of the detected limit and 1000

        var second = Answer.Of(await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("cursor", first["nextCursor"]!.GetValue<string>())));
        var page2 = Answer.Strings(second["items"]);
        Assert.Equal($"XPR-{page1.Count + 1}", page2[0]);
        Assert.Contains("IDs 1001–2000", second["summary"]!.GetValue<string>());

        var third = Answer.Of(await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("cursor", second["nextCursor"]!.GetValue<string>())));
        Assert.Equal(500, Answer.Strings(third["items"]).Count);
        Assert.False(third["more"]!.GetValue<bool>());
        Assert.Null(third["nextCursor"]);
    }

    [Fact] // Scenario: Changed since
    public async Task Changed_since_returns_only_newer_requirements()
    {
        _h.Polarion.Item("XPR-2").Updated = new DateTime(2026, 10, 5, 8, 0, 0, DateTimeKind.Utc);
        var a = Answer.Of(await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("changedSince", "2026-10-01")));
        Assert.Equal(["XPR-2"], Answer.Strings(a["items"]));
        Assert.Equal(1, _h.Polarion.Count("updated:[20261001 TO 30000101]"));
    }

    [Fact]
    public async Task Bad_date_is_explained()
    {
        var r = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("changedSince", "1.10.2026"));
        Assert.Equal("Parameter “changedSince” must be a date like 2026-10-01.", r.Text);
    }

    [Fact] // Scenario: Cursor of another query
    public async Task Cursor_of_another_filter_fails()
    {
        _h.Polarion.WorkItems.AddRange(Enumerable.Range(3, 1500).Select(i => $"XPR-{i}"));
        var first = Answer.Of(await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW")));
        var r = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("status", new[] { "done" }), ("cursor", first["nextCursor"]!.GetValue<string>()));
        Assert.True(r.IsError);
        Assert.Equal("Cursor does not match this query – start again without cursor", r.Text);
    }

    [Fact]
    public async Task Filters_are_joined_with_and()
    {
        _h.Polarion.Item("XPR-1").Status = "done";
        _h.Polarion.Item("XPR-2").Fields["priority"] = "high";
        var a = Answer.Of(await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("status", new[] { "open" }), ("query", "priority:high")));
        Assert.Equal(["XPR-2"], Answer.Strings(a["items"]));
        Assert.Equal(1, _h.Polarion.Count("type:(sysReq softwareRequirement) AND status:(open) AND (priority:high)"));
    }

    [Fact] // design D5: document filter
    public async Task Document_filter_keeps_document_order_and_other_filters()
    {
        _h.Polarion.WorkItems.AddRange(["XPR-3", "XPR-4"]);
        _h.Polarion.Item("XPR-4").Type = "testcase";
        _h.Polarion.Spaces["Design"] = [("SRS", "Software Requirements", ["XPR-3", "XPR-4", "XPR-1"])];
        var a = Answer.Of(await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("document", "Design/SRS")));
        Assert.Equal(["XPR-3", "XPR-1"], Answer.Strings(a["items"]));
        Assert.Equal(2, a["total"]!.GetValue<int>());

        var d = Answer.Of(await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("document", "SRS"))); // default space
        Assert.Equal(["XPR-1"], Answer.Strings(d["items"]));
    }

    [Fact]
    public async Task Unknown_document_is_named()
    {
        var r = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("document", "NOPE"));
        Assert.Equal("Unknown document “NOPE” in XPR_FW. Use polarion_list_documents.", r.Text);
    }

    [Fact] // design D5 deviation: the document filter needs bulk read
    public async Task Document_filter_without_bulk_read_is_refused()
    {
        _h.EditConnection("POLARION", c => c.Detection!.Features[Feature.BulkRead] = FeatureState.No);
        var r = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("document", "SRS"));
        Assert.Equal("Not supported by POLARION: read requirements in bulk (needed for the document filter)", r.Text);
    }

    [Fact] // Scenario "Requirements only": without mapping
    public async Task Without_mapping_every_requirement_tool_explains_the_setup()
    {
        _h.EditProject("POLARION", "XPR_FW", p => p.RequirementTypes = null);
        const string expected = "No requirement types set for XPR_FW. Work item types: sysReq, softwareRequirement, changeRequest, testcase. " +
            "Set them with: polarion-mcp project types POLARION/XPR_FW --set <types>";
        foreach (var (tool, args) in new (string, (string, object)[])[]
        {
            ("polarion_list_requirement_ids", []),
            ("polarion_list_fields", []),
            ("polarion_get_requirements", [("ids", new[] { "XPR-1" })]),
            ("polarion_get_links", [("ids", new[] { "XPR-1" })]),
        })
        {
            var r = await _h.Call(tool, [("project", "XPR_FW"), .. args]);
            Assert.True(r.IsError, tool);
            Assert.Equal(expected, r.Text);
        }
    }

    [Fact] // Scenario: Type that is not a requirement type
    public async Task Type_that_is_not_a_requirement_type_fails()
    {
        var r = await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW"), ("type", "testcase"));
        Assert.Equal("Unknown type “testcase” in XPR_FW. Requirement types: sysReq, softwareRequirement", r.Text);
    }

    [Fact]
    public async Task Only_requirement_types_are_listed()
    {
        _h.Polarion.WorkItems.Add("XPR-900");
        _h.Polarion.Item("XPR-900").Type = "testcase";
        var a = Answer.Of(await _h.Call("polarion_list_requirement_ids", ("project", "XPR_FW")));
        Assert.Equal(["XPR-1", "XPR-2"], Answer.Strings(a["items"]));
    }
}

// spec: requirement-tools, "Reading requirements", "Requirements only", "Response format and budget"
public sealed class GetRequirementsTests : IDisposable
{
    private readonly Harness _h = new();

    public GetRequirementsTests()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.Polarion.WorkItems.AddRange(["XPR-12", "XPR-40"]);
    }

    public void Dispose() => _h.Dispose();

    private Task<ToolResult> Get(object ids, object? fields = null) => fields is null
        ? _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", ids))
        : _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", ids), ("fields", fields));

    [Fact] // Scenario: Chosen fields
    public async Task Only_the_chosen_fields_are_returned()
    {
        _h.Polarion.Item("XPR-12").Fields["priority"] = "high";
        var a = Answer.Of(await Get(new[] { "XPR-12", "XPR-40" }, new[] { "status", "priority" }));
        var items = a["items"]!.AsArray();
        Assert.Equal(["id", "status", "priority"], items[0]!.AsObject().Select(p => p.Key));
        Assert.Equal(["id", "status"], items[1]!.AsObject().Select(p => p.Key)); // empty priority left out
        Assert.Equal(2, a["total"]!.GetValue<int>());
        Assert.False(a["more"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Defaults_are_title_type_status_updated()
    {
        var a = Answer.Of(await Get(new[] { "XPR-12" }));
        Assert.Equal(["id", "status", "title", "type", "updated"], a["items"]![0]!.AsObject().Select(p => p.Key).Order());
        Assert.Null(a["items"]![0]!["description"]);
    }

    [Fact] // Scenario: Unknown field
    public async Task Unknown_field_fails_before_anything_is_read()
    {
        var r = await Get(new[] { "XPR-12" }, new[] { "colour" });
        Assert.True(r.IsError);
        Assert.StartsWith("Unknown field “colour”. Fields: ", r.Text);
        Assert.Contains("status", r.Text);
        Assert.Equal(0, _h.Polarion.Count("id:(XPR-12"));
    }

    [Fact] // Scenario: Too many IDs
    public async Task More_than_200_ids_fail()
    {
        var r = await Get(Enumerable.Range(1, 201).Select(i => $"XPR-{i}").ToArray());
        Assert.True(r.IsError);
        Assert.Equal("At most 200 IDs per call", r.Text);
    }

    [Fact] // Scenario: Description as text
    public async Task All_fields_include_the_description_as_text()
    {
        _h.Polarion.Item("XPR-12").Description = "<p>Shall <b>stop</b></p><ul><li>within 2 s</li></ul>";
        var a = Answer.Of(await Get(new[] { "XPR-12" }, new[] { "all" }));
        var description = a["items"]![0]!["description"]!.GetValue<string>();
        Assert.Equal("Shall stop\n- within 2 s", description);
        Assert.Equal(1, _h.Polarion.Count("fields[workitems]=@all"));
    }

    [Fact] // Scenario: Instance without bulk read
    public async Task Without_bulk_read_the_ids_are_read_one_by_one()
    {
        var ids = Enumerable.Range(100, 12).Select(i => $"XPR-{i}").ToArray();
        _h.Polarion.WorkItems.AddRange(ids);
        var bulk = (await Get(ids)).Text;

        _h.EditConnection("POLARION", c => c.Detection!.Features[Feature.BulkRead] = FeatureState.No);
        _h.Polarion.Delay = TimeSpan.FromMilliseconds(20);
        var before = _h.Polarion.Requests.Count;
        var single = (await Get(ids)).Text;

        Assert.Equal(bulk, single);
        Assert.Equal(12, _h.Polarion.Requests.Count - before);
        Assert.True(_h.Polarion.PeakParallel <= 4, $"peak {_h.Polarion.PeakParallel}");
    }

    [Fact] // Scenario: Test case ID asked as requirement
    public async Task Test_case_and_missing_ids_are_named_in_notes()
    {
        _h.Polarion.WorkItems.Add("XPR-900");
        _h.Polarion.Item("XPR-900").Type = "testcase";
        var a = Answer.Of(await Get(new[] { "XPR-12", "XPR-900", "XPR-999" }));
        Assert.Equal(["XPR-12"], a["items"]!.AsArray().Select(i => i!["id"]!.GetValue<string>()));
        Assert.Contains("XPR-900: not a requirement", Answer.Notes(a));
        Assert.Contains("XPR-999: not found", Answer.Notes(a));
    }

    [Fact] // Scenario: Package larger than the budget
    public async Task Package_larger_than_the_budget_returns_remaining_ids()
    {
        var ids = Enumerable.Range(1000, 200).Select(i => $"XPR-{i}").ToArray();
        _h.Polarion.WorkItems.AddRange(ids);
        foreach (var id in ids)
        {
            _h.Polarion.Item(id).Description = "<p>" + new string('a', 400) + "</p>";
        }

        var r = await Get(ids, new[] { "all" });
        Assert.True(r.Text.Length <= 60_000, r.Text.Length.ToString());
        var a = Answer.Of(r);
        var shown = a["items"]!.AsArray().Select(i => i!["id"]!.GetValue<string>()).ToList();
        var remaining = Answer.Strings(a["remainingIds"]);
        Assert.True(a["more"]!.GetValue<bool>());
        Assert.NotEmpty(shown);
        Assert.Equal(ids, shown.Concat(remaining));
        Assert.Contains($"{remaining.Count} more in remainingIds", a["summary"]!.GetValue<string>());
    }

    [Fact] // Scenario: Single item larger than the budget
    public async Task Single_item_larger_than_the_budget_is_cut()
    {
        new SettingsStore(_h.Paths, TextWriter.Null).Save(new ServerSettings { ResponseBudgetChars = 10_000 });
        _h.Polarion.Item("XPR-12").Description = "<p>" + new string('a', 30_000) + "</p>";
        var r = await Get(new[] { "XPR-12" }, new[] { "all" });
        Assert.True(r.Text.Length <= 10_000, r.Text.Length.ToString());
        var a = Answer.Of(r);
        Assert.EndsWith("… [truncated]", a["items"]![0]!["description"]!.GetValue<string>());
        Assert.Contains("XPR-12: text cut to fit the response budget", Answer.Notes(a));
    }

    [Fact] // server-settings, Scenario: Changed while running
    public async Task Changed_budget_applies_on_the_next_call()
    {
        var ids = Enumerable.Range(1000, 60).Select(i => $"XPR-{i}").ToArray();
        _h.Polarion.WorkItems.AddRange(ids);
        foreach (var id in ids)
        {
            _h.Polarion.Item(id).Description = "<p>" + new string('a', 400) + "</p>";
        }

        Assert.Null(Answer.Of(await Get(ids, new[] { "all" }))["remainingIds"]);
        new SettingsStore(_h.Paths, TextWriter.Null).Save(new ServerSettings { ResponseBudgetChars = 20_000 });
        Assert.NotNull(Answer.Of(await Get(ids, new[] { "all" }))["remainingIds"]);
    }
}

// spec: requirement-tools, "Links"
public sealed class GetLinksTests : IDisposable
{
    private readonly Harness _h = new();

    public GetLinksTests()
    {
        _h.Polarion.Projects.Add(("SEC", "Security"));
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        _h.Polarion.WorkItems.AddRange(["XPR-12", "XPR-13", "XPR-900"]);
        _h.Polarion.Item("XPR-900").Type = "testcase";
        _h.Polarion.Item("XPR-900").Title = "Brake test";
        _h.Polarion.Item("XPR-900").Links.Add(("verifies", "XPR_FW", "XPR-12"));
        _h.Polarion.Item("XPR-12").Links.Add(("parent", "XPR_FW", "XPR-13"));
    }

    public void Dispose() => _h.Dispose();

    private Task<ToolResult> Links(params (string, object)[] extra) =>
        _h.Call("polarion_get_links", [("project", "XPR_FW"), ("ids", new[] { "XPR-12" }), .. extra]);

    private static List<JsonNode> LinksOf(JsonNode a, string id) =>
        a["items"]!.AsArray().Single(i => i!["id"]!.GetValue<string>() == id)!["links"]!.AsArray().Select(l => l!).ToList();

    [Fact] // Scenario: Requirement linked to a test case
    public async Task Incoming_link_from_a_test_case()
    {
        var a = Answer.Of(await Links());
        var incoming = LinksOf(a, "XPR-12").Single(l => l["direction"]!.GetValue<string>() == "in");
        Assert.Equal("XPR-900", incoming["id"]!.GetValue<string>());
        Assert.Equal("verifies", incoming["role"]!.GetValue<string>());
        Assert.Equal("testcase", incoming["type"]!.GetValue<string>());
        Assert.Equal("Brake test", incoming["title"]!.GetValue<string>());
        Assert.Null(incoming["project"]); // same project

        var outgoing = LinksOf(a, "XPR-12").Single(l => l["direction"]!.GetValue<string>() == "out");
        Assert.Equal("XPR-13", outgoing["id"]!.GetValue<string>());
        Assert.Equal("parent", outgoing["role"]!.GetValue<string>());
    }

    [Fact]
    public async Task Role_and_direction_filter()
    {
        var onlyOut = Answer.Of(await Links(("direction", "out")));
        Assert.All(LinksOf(onlyOut, "XPR-12"), l => Assert.Equal("out", l["direction"]!.GetValue<string>()));
        Assert.Equal(0, _h.Polarion.Count("linkedWorkItems:("));

        var verifies = Answer.Of(await Links(("roles", new[] { "verifies" })));
        Assert.Equal(["XPR-900"], LinksOf(verifies, "XPR-12").Select(l => l["id"]!.GetValue<string>()));

        var bad = await Links(("roles", new[] { "blocks" }));
        Assert.Equal("Unknown link role “blocks” in XPR_FW. Link roles: verifies, parent, depends_on", bad.Text);

        var badDirection = await Links(("direction", "sideways"));
        Assert.Equal("Parameter “direction” must be out, in or both.", badDirection.Text);
    }

    [Fact] // Scenario: Target without read access
    public async Task Targets_in_unknown_projects_are_counted_in_notes()
    {
        foreach (var t in new[] { "SEC-1", "SEC-2", "SEC-3" })
        {
            _h.Polarion.Item("XPR-12").Links.Add(("depends_on", "SEC", t));
        }

        var a = Answer.Of(await Links());
        Assert.Contains("SEC: no read access – 3 links left out", Answer.Notes(a));
        Assert.DoesNotContain(LinksOf(a, "XPR-12"), l => l["id"]!.GetValue<string>().StartsWith("SEC", StringComparison.Ordinal));
        Assert.Equal(0, _h.Polarion.Count("/projects/SEC/"));
    }

    [Fact]
    public async Task Targets_in_hidden_or_forbidden_projects_are_left_out()
    {
        _h.Polarion.WorkItems.Add("LAB-1");
        _h.Polarion.Item("LAB-1").Project = "LAB";
        _h.Polarion.Item("XPR-12").Links.Add(("depends_on", "LAB", "LAB-1"));

        _h.Polarion.Forbidden.Add("LAB");
        var forbidden = Answer.Of(await Links(("direction", "out")));
        Assert.Contains("LAB: no read access – 1 links left out", Answer.Notes(forbidden));

        _h.Polarion.Forbidden.Clear();
        var visible = Answer.Of(await Links(("direction", "out")));
        var lab = LinksOf(visible, "XPR-12").Single(l => l["id"]!.GetValue<string>() == "LAB-1");
        Assert.Equal("LAB", lab["project"]!.GetValue<string>());

        _h.EditProject("POLARION", "LAB", p => p.Visible = false);
        var hidden = Answer.Of(await Links(("direction", "out")));
        Assert.Contains("LAB: no read access – 1 links left out", Answer.Notes(hidden));
    }

    [Fact]
    public async Task Deleted_target_is_named()
    {
        _h.Polarion.Item("XPR-12").Links.Add(("parent", "XPR_FW", "XPR-777"));
        var a = Answer.Of(await Links(("direction", "out")));
        Assert.Contains("XPR-777: linked work item not found (deleted?)", Answer.Notes(a));
    }

    [Fact] // Scenario: Incoming links not supported
    public async Task Rejected_incoming_query_keeps_outgoing_links()
    {
        _h.Polarion.IncomingQuery = false;
        var a = Answer.Of(await Links());
        Assert.Contains("incoming links not supported by this instance", Answer.Notes(a));
        Assert.Equal(["XPR-13"], LinksOf(a, "XPR-12").Select(l => l["id"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Without_bulk_read_links_come_from_the_link_endpoint()
    {
        _h.EditConnection("POLARION", c => c.Detection!.Features[Feature.BulkRead] = FeatureState.No);
        var a = Answer.Of(await Links(("direction", "out")));
        Assert.Equal(["XPR-13"], LinksOf(a, "XPR-12").Select(l => l["id"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Requirement_without_links_has_an_empty_list()
    {
        var a = Answer.Of(await _h.Call("polarion_get_links", ("project", "XPR_FW"), ("ids", new[] { "XPR-1" })));
        Assert.Empty(LinksOf(a, "XPR-1"));
        Assert.Contains("0 links for 1 requirements", a["summary"]!.GetValue<string>());
    }
}

// spec: requirement-tools, "Read tools send only GET"
public sealed class ReadToolGuardTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: All read tools against the fake
    public async Task Every_request_of_every_read_tool_is_get()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        _h.Polarion.Item("XPR-1").Links.Add(("verifies", "XPR_FW", "XPR-2"));
        var calls = new (string, (string, object)[])[]
        {
            ("polarion_list_documents", []),
            ("polarion_list_fields", [("type", "sysReq")]),
            ("polarion_list_requirement_ids", [("type", "sysReq"), ("status", new[] { "open" }), ("query", "status:open"), ("document", "SRS"), ("changedSince", "2026-01-01")]),
            ("polarion_get_requirements", [("ids", new[] { "XPR-1", "XPR-2", "XPR-9" }), ("fields", new[] { "all" })]),
            ("polarion_get_links", [("ids", new[] { "XPR-1", "XPR-2" }), ("roles", new[] { "verifies" }), ("direction", "both")]),
        };
        foreach (var (tool, args) in calls)
        {
            var r = await _h.Call(tool, [("project", "XPR_FW"), .. args]);
            Assert.False(r.IsError, $"{tool}: {r.Text}");
        }

        _h.EditConnection("POLARION", c => c.Detection!.Features[Feature.BulkRead] = FeatureState.No);
        Assert.False((await _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", new[] { "XPR-1" }))).IsError);

        Assert.True(_h.Observer.Requests.Count > 10);
        Assert.All(_h.Observer.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
        Assert.All(_h.Polarion.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task Audit_log_holds_ids_but_no_texts()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        await _h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", new[] { "XPR-1" }), ("fields", new[] { "all" }));
        Assert.Equal(1, _h.Records().Single().Items);
        Assert.DoesNotContain("Secret requirement text", _h.AllFileText());
    }
}
