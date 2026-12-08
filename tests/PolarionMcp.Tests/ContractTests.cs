using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Tools;
using PolarionMcp.TestShared;

namespace PolarionMcp.Tests;

// spec: contract-tests, "Contract schema" (validator, design Decision 3)
public sealed class ContractSchemaTests
{
    private static ContractSchema Schema(string defs, string endpoint = """{"200":{"$ref":"#/$defs/x"}}""") =>
        new(JsonNode.Parse("{\"endpoints\":{\"/e\":" + endpoint + "},\"$defs\":{\"x\":" + defs + "}}")!.AsObject());

    private static IReadOnlyList<string> Check(string defs, string body) => Schema(defs).Validate("/e", 200, JsonNode.Parse(body));

    [Theory]
    [InlineData("""{"type":"string"}""", "\"a\"", "1")]
    [InlineData("""{"type":["object","null"]}""", "null", "[]")]
    [InlineData("""{"type":"integer"}""", "3", "3.5")]
    [InlineData("""{"type":"number"}""", "3.5", "\"3\"")]
    [InlineData("""{"type":"object","required":["id"]}""", """{"id":1}""", """{"name":1}""")]
    [InlineData("""{"type":"object","properties":{"id":{"type":"string"}}}""", """{"id":"a","extra":1}""", """{"id":2}""")]
    [InlineData("""{"type":"object","additionalProperties":{"type":"string"}}""", """{"a":"x"}""", """{"a":1}""")]
    [InlineData("""{"type":"object","additionalProperties":false}""", "{}", """{"a":1}""")]
    [InlineData("""{"type":"array","items":{"type":"string"}}""", """["a"]""", """["a",1]""")]
    [InlineData("""{"type":"array","minItems":1}""", """[1]""", "[]")]
    [InlineData("""{"enum":["a","b"]}""", "\"b\"", "\"c\"")]
    [InlineData("""{"const":"workitems"}""", "\"workitems\"", "\"documents\"")]
    [InlineData("""{"anyOf":[{"type":"string"},{"type":"null"}]}""", "null", "1")]
    public void Keyword_accepts_valid_and_rejects_invalid(string schema, string valid, string invalid)
    {
        Assert.Empty(Check(schema, valid));
        Assert.NotEmpty(Check(schema, invalid));
    }

    [Fact]
    public void Ref_points_into_defs()
    {
        var schema = new ContractSchema(JsonNode.Parse("""
            {"endpoints":{"/e":{"200":{"$ref":"#/$defs/item"}}},"$defs":{"item":{"type":"object","properties":{"id":{"$ref":"#/$defs/id"}}},"id":{"type":"string"}}}
            """)!.AsObject());
        Assert.Empty(schema.Validate("/e", 200, JsonNode.Parse("""{"id":"a"}""")));
        Assert.NotEmpty(schema.Validate("/e", 200, JsonNode.Parse("""{"id":1}""")));
    }

    [Fact]
    public void Unknown_keyword_fails_instead_of_being_ignored()
    {
        var ex = Assert.Throws<ContractSchemaException>(() => Schema("""{"type":"string","pattern":"^a"}"""));
        Assert.Contains("'pattern'", ex.Message);
    }

    [Fact]
    public void Error_names_the_json_path()
    {
        var errors = Check("""{"type":"object","properties":{"data":{"type":"array","items":{"type":"object","required":["id"]}}}}""", """{"data":[{"id":"a"},{"x":1}]}""");
        Assert.Equal(["$.data[1].id: required member missing"], errors);
    }

    [Fact]
    public void Error_statuses_use_the_error_schema()
    {
        var schema = Schema("""{"type":"object"}""", """{"200":{"$ref":"#/$defs/x"},"error":{"type":"object","required":["errors"]}}""");
        Assert.Empty(schema.Validate("/e", 200, JsonNode.Parse("{}")));
        Assert.NotEmpty(schema.Validate("/e", 404, JsonNode.Parse("{}")));
    }

    [Theory]
    [InlineData("/projects/PROJ-X/workitems?query=id%3A(A)", "/projects/{project}/workitems")]
    [InlineData("/projects/{project}/workitems/{workItem}/linkedworkitems?page%5Bsize%5D=5", "/projects/{project}/workitems/{workItem}/linkedworkitems")]
    [InlineData("/projects/P/workitems/fields/type/actions/getAvailableOptions", "/projects/{project}/workitems/fields/{field}/actions/getAvailableOptions")]
    [InlineData("/projects/P/spaces/_default/documents", "/projects/{project}/spaces/{space}/documents")]
    [InlineData("/projects/P/documents", "/projects/{project}/documents")]
    [InlineData("/revisions", null)]
    public void Endpoint_template_of_a_path(string path, string? template) => Assert.Equal(template, ContractSchema.EndpointOf(path));
}

// spec: contract-tests, "Contract schema", "Example responses"
public sealed class ContractExampleTests
{
    /// <summary>Paths only the probe calls for diagnosis; the server never reads them.</summary>
    private static readonly string[] ProbeOnly = ["/", "/revisions"];

    [Fact] // Scenario: Endpoint without schema
    public async Task Every_called_endpoint_has_a_schema()
    {
        using var h = RequirementFixture.Create();
        h.Polarion.Documents["XPR_FW"] = [new("Specs", "SRS", "System Requirements", ["XPR-12"])];
        h.Polarion.FieldsMetadata = true;
        var ct = TestContext.Current.CancellationToken;
        var connection = h.Store.Load().Connections.Single();

        await new CapabilityDetector().DetectAsync(h.Clients.Create(connection, Harness.Token), ct);
        await TypeDetector.DetectProjectAsync(h.Clients.Create(connection, Harness.Token), "XPR_FW", ct);
        await new Probe(h.Clients.Create(connection, Harness.Token), TextWriter.Null).RunAsync(null, ct);
        h.EditConnection("POLARION", c => { c.Detection!.Features[Feature.FieldsMetadata] = FeatureState.Yes; c.Detection.FieldsMetadataScope = "project"; });
        foreach (var (tool, args) in ToolCalls)
        {
            var (r, _) = await h.Call(tool, args);
            Assert.False(r.IsError, $"{tool}: {r.Text}");
        }

        // Without "bulk read" the tools read work items one by one.
        h.EditConnection("POLARION", c => c.Detection!.Features[Feature.BulkRead] = FeatureState.No);
        var (single, _) = await h.Call("polarion_get_requirements", ("project", "XPR_FW"), ("ids", new[] { "XPR-12" }));
        Assert.False(single.IsError, single.Text);

        var rest = new Uri(Harness.Url).AbsolutePath + "/rest/v1";
        var paths = h.Polarion.Requests.Select(r => r.RequestUri!.AbsolutePath[rest.Length..]).Select(p => p.Length == 0 ? "/" : p).Distinct().ToList();
        var schema = ContractSchema.Load();
        var missing = paths.Where(p => !ProbeOnly.Contains(p))
            .Where(p => ContractSchema.EndpointOf(p) is not { } e || !schema.Endpoints.ContainsKey(e))
            .ToList();
        Assert.True(missing.Count == 0, "Called without schema: " + string.Join(", ", missing));
        Assert.Equal(schema.Endpoints.Keys.Order(StringComparer.Ordinal), paths.Select(ContractSchema.EndpointOf).OfType<string>().Distinct().Order(StringComparer.Ordinal));
    }

    private static readonly (string Tool, (string, object)[] Args)[] ToolCalls =
    [
        ("polarion_list_projects", []),
        ("polarion_ping", [("connection", "POLARION")]),
        ("polarion_list_documents", [("project", "XPR_FW")]),
        ("polarion_list_fields", [("project", "XPR_FW")]),
        ("polarion_list_requirement_ids", [("project", "XPR_FW")]),
        ("polarion_list_requirement_ids", [("project", "XPR_FW"), ("document", "Specs/SRS")]),
        ("polarion_get_requirements", [("project", "XPR_FW"), ("ids", new[] { "XPR-12" }), ("fields", new[] { "all" })]),
        ("polarion_get_links", [("project", "XPR_FW"), ("ids", new[] { "XPR-12" })]),
    ];

    [Fact] // Scenario: Invalid example (and every example is valid)
    public void Every_example_matches_the_schema()
    {
        var schema = ContractSchema.Load();
        var examples = ContractExample.LoadAll();
        Assert.NotEmpty(examples);
        var problems = new List<string>();
        foreach (var e in examples)
        {
            if (e.Endpoint is not { } endpoint)
            {
                problems.Add($"{e.File}: path {e.Path} is no endpoint of the contract");
                continue;
            }

            problems.AddRange(schema.Validate(endpoint, e.Status, e.Body).Select(p => $"{e.File}: {p}"));
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems));
        var covered = examples.Where(e => e.Status == 200).Select(e => e.Endpoint).ToHashSet();
        var uncovered = schema.Endpoints.Keys.Where(k => !covered.Contains(k)).ToList();
        Assert.True(uncovered.Count == 0, "Endpoints without a 200 example: " + string.Join(", ", uncovered));
    }

    [Fact] // Scenario: Invalid example
    public void Broken_example_names_file_and_json_path()
    {
        var folder = Path.Combine(Path.GetTempPath(), "polarion-mcp-contract", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var original = JsonNode.Parse(File.ReadAllText(Path.Combine(ContractSchema.FixturesFolder, "workitems-basic.json")))!;
            original["body"]!["data"]![1]!.AsObject().Remove("id");
            File.WriteAllText(Path.Combine(folder, "broken.json"), original.ToJsonString());
            var e = ContractExample.Load(Path.Combine(folder, "broken.json"));
            var errors = ContractSchema.Load().Validate(e.Endpoint!, e.Status, e.Body);
            Assert.Equal(["$.data[1].id: required member missing"], errors);
            Assert.Equal("broken.json", e.File);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact] // Scenario: New example from the company instance
    public async Task Probe_output_is_a_valid_example()
    {
        using var h = RequirementFixture.Create();
        h.Polarion.Documents["XPR_FW"] = [new("Specs", "SRS", "System Requirements", ["XPR-12"])];
        h.Polarion.FieldsMetadata = true;
        var connection = h.Store.Load().Connections.Single();
        var folder = Path.Combine(h.Root, "probe-results");
        await new Probe(h.Clients.Create(connection, Harness.Token), TextWriter.Null).RunAsync(folder, TestContext.Current.CancellationToken);

        var schema = ContractSchema.Load();
        var examples = ContractExample.LoadAll(folder).Where(e => e.Endpoint is not null).ToList();
        Assert.Contains(examples, e => e.File == "linked-workitems.json" && e.Status == 200);
        var problems = examples.SelectMany(e => schema.Validate(e.Endpoint!, e.Status, e.Body).Select(p => $"{e.File}: {p}")).ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}

/// <summary>
/// Answers every REST call with the example of its endpoint from tests/fixtures (design Decision 4):
/// getAvailableOptions by field, the work item list by query, everything else by endpoint.
/// </summary>
internal sealed class FixturePolarion : HttpMessageHandler
{
    private readonly IReadOnlyList<ContractExample> _examples = ContractExample.LoadAll().Where(e => e.Status == 200).ToList();

    public List<string> Served { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var rest = new Uri(Harness.Url).AbsolutePath + "/rest/v1";
        var pathAndQuery = Uri.UnescapeDataString(request.RequestUri!.PathAndQuery)[rest.Length..];
        var endpoint = ContractSchema.EndpointOf(pathAndQuery);
        var candidates = _examples.Where(e => e.Endpoint == endpoint).ToList();
        var example = endpoint switch
        {
            null => null,
            _ when endpoint.EndsWith("getAvailableOptions", StringComparison.Ordinal) =>
                candidates.FirstOrDefault(e => pathAndQuery.Contains($"/fields/{e.File["field-options-".Length..^".json".Length]}/", StringComparison.Ordinal)),
            "/projects/{project}/workitems" => candidates.First(e => e.File == (pathAndQuery.Contains("query=", StringComparison.Ordinal) && pathAndQuery.Contains("id:", StringComparison.Ordinal) ? "workitems-bulk.json" : "workitems-basic.json")),
            _ => candidates.FirstOrDefault(),
        };
        if (example is null)
        {
            return Task.FromResult(FakePolarion.Json(HttpStatusCode.NotFound, """{"errors":[{"status":"404","detail":"No example"}]}"""));
        }

        lock (Served)
        {
            Served.Add(example.File);
        }

        var response = FakePolarion.Json(HttpStatusCode.OK, example.Body!.ToJsonString());
        response.Headers.Add("X-Polarion-Version", "2512");
        return Task.FromResult(response);
    }
}

// spec: contract-tests, "Example responses" (Scenario: Example read by the tools)
public sealed class ExamplesReadTests : IDisposable
{
    private readonly FixturePolarion _fixtures = new();
    private readonly Harness _h;

    public ExamplesReadTests()
    {
        _h = new Harness(_fixtures);
        _h.AddConnection("POLARION", "PROJ-X");
        _h.EditProject("POLARION", "PROJ-X", p => RequirementMapping.ApplyTypes(p,
            [new("sysReq", "System Requirement"), new("softwareRequirement", "Software Requirement")], [new("parent", "has parent")], DateTimeOffset.UtcNow));
    }

    public void Dispose() => _h.Dispose();

    private Connection Connection => _h.Store.Load().Connections.Single();

    public static TheoryData<string> Endpoints() => [.. ContractSchema.Load().Endpoints.Keys];

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task Examples_are_read_by_client_and_tools(string endpoint)
    {
        var ct = TestContext.Current.CancellationToken;
        var client = _h.Clients.Create(Connection, Harness.Token);
        switch (endpoint)
        {
            case "/projects":
            {
                var outcome = await new CapabilityDetector().DetectAsync(client, ct);
                Assert.Null(outcome.Result.Error);
                Assert.Equal(["PROJ-X", "PROJ-Y"], outcome.Projects!.Select(p => p.Id));
                Assert.Equal("Project X", outcome.Projects![0].Name);
                Assert.Equal("2512", outcome.Result.Version);
                break;
            }

            case "/projects/{project}":
            {
                using var doc = await client.GetAsync("/projects/PROJ-X", ct);
                Assert.Equal("Project X", CapabilityDetector.Attr(doc.RootElement.GetProperty("data"), "name"));
                break;
            }

            case "/projects/{project}/workitems":
            {
                var (r, json) = await _h.Call("polarion_list_requirement_ids", ("project", "PROJ-X"));
                Assert.False(r.IsError, r.Text);
                Assert.Equal(["PX-1", "PX-2"], json!["ids"].Strings());
                Assert.Equal(120, json["total"]!.GetValue<int>());
                break;
            }

            case "/projects/{project}/workitems/{workItem}":
            {
                using var doc = await client.GetAsync("/projects/PROJ-X/workitems/PX-1?fields%5Bworkitems%5D=%40all", ct);
                var data = doc.RootElement.GetProperty("data");
                Assert.Equal("Brake signal timeout", CapabilityDetector.Attr(data, "title"));
                Assert.Equal("PX-1", WorkItemReader.ShortId(CapabilityDetector.Str(data, "id")!));
                break;
            }

            case "/projects/{project}/workitems/{workItem}/linkedworkitems":
            {
                var (r, json) = await _h.Call("polarion_get_links", ("project", "PROJ-X"), ("ids", new[] { "PX-1" }));
                Assert.False(r.IsError, r.Text);
                Assert.Contains("PX-2", json!.ToJsonString());
                Assert.Contains("parent", json.ToJsonString());
                break;
            }

            case "/projects/{project}/workitems/fields/{field}/actions/getAvailableOptions":
            {
                var (types, roles) = (await TypeDetector.DetectProjectAsync(client, "PROJ-X", ct))!.Value;
                Assert.Equal(["sysReq", "softwareRequirement", "testCase", "changeRequest"], types.Select(t => t.Id));
                Assert.Equal(["sysReq", "softwareRequirement"], RequirementMapping.Auto(types));
                Assert.Equal(["parent", "verifies"], roles!.Select(r => r.Id));
                break;
            }

            case "/projects/{project}/actions/getFieldsMetadata" or "/actions/getFieldsMetadata":
            {
                var scope = endpoint.StartsWith("/projects", StringComparison.Ordinal) ? "project" : "global";
                _h.EditConnection("POLARION", c => { c.Detection!.Features[Feature.FieldsMetadata] = FeatureState.Yes; c.Detection.FieldsMetadataScope = scope; });
                var (r, json) = await _h.Call("polarion_list_fields", ("project", "PROJ-X"));
                Assert.False(r.IsError, r.Text);
                Assert.Equal("fields metadata", json!["source"]!.GetValue<string>());
                var ids = json["fields"]!.AsArray().Select(f => f!["id"]!.GetValue<string>()).ToList();
                Assert.Contains("title", ids);
                Assert.Contains("author", ids);
                Assert.Equal(scope == "project", ids.Contains("asil"));
                Assert.True(_fixtures.Served.Contains(scope == "project" ? "fields-metadata-project.json" : "fields-metadata-global.json"), string.Join(", ", _fixtures.Served));
                break;
            }

            case "/projects/{project}/documents":
            {
                var (r, json) = await _h.Call("polarion_list_documents", ("project", "PROJ-X"));
                Assert.False(r.IsError, r.Text);
                Assert.Equal("""[{"space":"Software","id":"SoftwareRequirements","title":"Software Requirements"},{"space":"_default","id":"SystemSpecification","title":"System Specification"}]""",
                    json!["documents"]!.ToJsonString());
                break;
            }

            case "/projects/{project}/spaces/{space}/documents":
            {
                _h.EditConnection("POLARION", c => c.Detection!.DocumentListScope = "default-space");
                var (r, json) = await _h.Call("polarion_list_documents", ("project", "PROJ-X"));
                Assert.False(r.IsError, r.Text);
                Assert.Equal("SystemSpecification", json!["documents"]![0]!["id"]!.GetValue<string>());
                Assert.Equal(1, json["total"]!.GetValue<int>());
                break;
            }

            case "/projects/{project}/spaces/{space}/documents/{document}/parts":
            {
                var (r, json) = await _h.Call("polarion_list_requirement_ids", ("project", "PROJ-X"), ("document", "SystemSpecification"));
                Assert.False(r.IsError, r.Text);
                Assert.Equal(["PX-1", "PX-2"], json!["ids"].Strings());
                break;
            }

            default:
                Assert.Fail($"No read check for endpoint {endpoint} – add one here");
                break;
        }

        Assert.NotEmpty(_fixtures.Served);
    }

    [Fact] // Scenario: Example read by the tools
    public async Task Example_of_the_work_item_list_serves_get_requirements()
    {
        var (r, json) = await _h.Call("polarion_get_requirements", ("project", "PROJ-X"), ("ids", new[] { "PX-1", "PX-2" }), ("fields", new[] { "title", "status", "description" }));
        Assert.False(r.IsError, r.Text);
        var first = json!["requirements"]![0]!;
        Assert.Equal("Brake signal timeout", first["title"]!.GetValue<string>());
        Assert.Equal("The system shall raise an alarm.", first["description"]!.GetValue<string>());
    }
}
