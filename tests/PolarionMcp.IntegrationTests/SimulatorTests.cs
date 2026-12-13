using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using PolarionMcp.TestShared;
using PolarionSimulator;

namespace PolarionMcp.IntegrationTests;

/// <summary>A started simulator plus an HTTP client that trusts its certificate (only for these tests).</summary>
public sealed class Sim : IAsyncDisposable
{
    private Sim(SimulatorHost host, HttpClient http)
    {
        Host = host;
        Http = http;
    }

    public SimulatorHost Host { get; }

    public HttpClient Http { get; }

    public static async Task<Sim> StartAsync(SimVariants? variants = null, int seed = 4711, string? controlKey = null)
    {
        var host = await SimulatorHost.StartAsync(new SimulatorOptions { Variants = variants ?? new SimVariants(), Seed = seed, ControlKey = controlKey });
        var thumbprint = host.Certificate.Thumbprint;
        var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, cert, _, _) => cert?.Thumbprint == thumbprint };
        return new Sim(host, new HttpClient(handler) { BaseAddress = new Uri(host.BaseUrl + "/rest/v1/") });
    }

    public async Task<(HttpStatusCode Status, JsonNode? Body, HttpResponseMessage Response)> GetAsync(string path, string? token = SimTokens.Read, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, path.TrimStart('/'));
        if (token is not null)
        {
            request.Headers.Authorization = new("Bearer", token);
        }

        var response = await Http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text), response);
    }

    public async Task<HttpStatusCode> ControlAsync(HttpMethod method, string path, object? body = null, string? key = null)
    {
        using var request = new HttpRequestMessage(method, Host.ControlUrl + path);
        request.Headers.Add(SimulatorHost.ControlHeader, key ?? Host.ControlKey);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        using var response = await Http.SendAsync(request);
        return response.StatusCode;
    }

    public Task<HttpStatusCode> FaultAsync(object fault) => ControlAsync(HttpMethod.Post, "/faults", fault);

    public async Task<JsonArray> RequestLogAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Host.ControlUrl + "/requests");
        request.Headers.Add(SimulatorHost.ControlHeader, Host.ControlKey);
        using var response = await Http.SendAsync(request);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsArray();
    }

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await Host.DisposeAsync();
    }
}

internal static class JsonExtensions
{
    public static List<string> Ids(this JsonNode? body) =>
        body!["data"]!.AsArray().Select(d => d!["id"]!.GetValue<string>()).ToList();
}

// spec: polarion-simulator, "HTTPS on the loopback interface"
public sealed class SimulatorStartTests
{
    [Fact] // Scenario: Start with a free port
    public async Task Simulator_starts_on_loopback_over_https()
    {
        await using var sim = await Sim.StartAsync();
        Assert.Matches(@"^https://127\.0\.0\.1:\d+/polarion$", sim.Host.BaseUrl);
        Assert.NotEqual(0, new Uri(sim.Host.BaseUrl).Port);
        var (status, body, response) = await sim.GetAsync("/projects");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("2512", response.Headers.GetValues("X-Polarion-Version").Single());
        Assert.Equal(4, body!["meta"]!["totalCount"]!.GetValue<int>());
    }

    [Fact]
    public async Task Plain_http_is_not_served()
    {
        await using var sim = await Sim.StartAsync();
        using var http = new HttpClient();
        var url = sim.Host.BaseUrl.Replace("https://", "http://", StringComparison.Ordinal) + "/rest/v1/projects";
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => http.GetAsync(url, TestContext.Current.CancellationToken));
    }

    [Fact] // Scenario: Try the server by hand (start line)
    public void Variant_arguments_are_parsed()
    {
        var v = SimVariants.Parse(["version=2410", "bulkRead=off", "documentList=off", "expiredToken=on"]);
        Assert.Equal(new SimVariants { Version = "2410", BulkRead = false, DocumentList = false, ExpiredToken = true }, v);
        Assert.Throws<ArgumentException>(() => SimVariants.Parse(["history=on"]));
    }
}

// spec: polarion-simulator, "Seeded test data"
public sealed class SimulatorDataTests
{
    [Fact] // Scenario: Same data on every run
    public async Task Same_seed_same_data()
    {
        await using var a = await Sim.StartAsync();
        await using var b = await Sim.StartAsync();
        await using var other = await Sim.StartAsync(seed: 1);
        const string path = "/projects/SIM_MEDIUM/workitems?page[size]=50&page[number]=7&fields[workitems]=@all";
        var bodyA = (await a.GetAsync(path)).Body!.ToJsonString().Replace(a.Host.BaseUrl, "", StringComparison.Ordinal);
        var bodyB = (await b.GetAsync(path)).Body!.ToJsonString().Replace(b.Host.BaseUrl, "", StringComparison.Ordinal);
        var bodyOther = (await other.GetAsync(path)).Body!.ToJsonString().Replace(other.Host.BaseUrl, "", StringComparison.Ordinal);
        Assert.Equal(bodyA, bodyB);
        Assert.NotEqual(bodyA, bodyOther);
    }

    [Fact]
    public void Requirement_counts_match_the_spec()
    {
        var data = new SimData(4711);
        foreach (var (project, count) in SimData.RequirementCounts)
        {
            var p = data.Project(project)!;
            var reqTypes = p.Types.Where(t => t.Id is not ("testCase" or "changeRequest")).Select(t => t.Id).ToHashSet();
            Assert.Equal(count, p.Items.Count(i => reqTypes.Contains(i.Type)));
        }
    }

    [Fact] // Scenario: Project-specific requirement types
    public async Task Project_specific_requirement_types()
    {
        await using var sim = await Sim.StartAsync();
        var small = (await sim.GetAsync("/projects/SIM_SMALL/workitems/fields/type/actions/getAvailableOptions")).Body.Ids();
        var medium = (await sim.GetAsync("/projects/SIM_MEDIUM/workitems/fields/type/actions/getAvailableOptions")).Body.Ids();
        Assert.Equal(["sysReq", "softwareRequirement", "testCase", "changeRequest"], small);
        Assert.Equal(["customerRequirement", "testCase", "changeRequest"], medium);
        var roles = (await sim.GetAsync("/projects/SIM_SMALL/workitems/fields/linkedWorkItems/actions/getAvailableOptions")).Body.Ids();
        Assert.Equal(["parent", "verifies", "relates_to"], roles);
    }

    [Fact] // Scenarios: Link to a deleted work item, Link cycle
    public async Task Planted_links_exist()
    {
        await using var sim = await Sim.StartAsync();
        async Task<List<string>> Targets(string id) =>
            (await sim.GetAsync($"/projects/SIM_SMALL/workitems/{id}/linkedworkitems")).Body!["data"]!.AsArray()
                .Select(l => l!["relationships"]!["workItem"]!["data"]!["id"]!.GetValue<string>()).ToList();

        Assert.Contains("SIM_SMALL/SIMS-2", await Targets("SIMS-1"));
        Assert.Contains("SIM_SMALL/SIMS-3", await Targets("SIMS-2"));
        Assert.Contains("SIM_SMALL/SIMS-1", await Targets("SIMS-3"));
        Assert.Contains("SIM_HIDDEN/SIMH-1", await Targets("SIMS-4"));
        Assert.Contains("SIM_MEDIUM/SIMM-1", await Targets("SIMS-6"));
        Assert.Contains($"SIM_SMALL/{SimData.DeletedId}", await Targets("SIMS-5"));
        Assert.Equal(HttpStatusCode.NotFound, (await sim.GetAsync($"/projects/SIM_SMALL/workitems/{SimData.DeletedId}")).Status);
    }

    [Fact]
    public async Task Documents_span_spaces_and_parts_point_to_work_items()
    {
        await using var sim = await Sim.StartAsync();
        Assert.Equal(["SIM_SMALL/_default/SystemSpecification", "SIM_SMALL/Software/SoftwareRequirements"], (await sim.GetAsync("/projects/SIM_SMALL/documents")).Body.Ids());
        Assert.Equal(["SIM_SMALL/Software/SoftwareRequirements"], (await sim.GetAsync("/projects/SIM_SMALL/spaces/Software/documents")).Body.Ids());
        var parts = (await sim.GetAsync("/projects/SIM_SMALL/spaces/Software/documents/SoftwareRequirements/parts")).Body!["data"]!.AsArray();
        Assert.Equal("heading", parts[0]!["attributes"]!["type"]!.GetValue<string>());
        Assert.Equal(23, parts.Count);
        Assert.Equal("heading", parts[1]!["attributes"]!["type"]!.GetValue<string>());
        Assert.Equal("SIM_SMALL/SIMS-31", parts[2]!["relationships"]!["workItem"]!["data"]!["id"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NotFound, (await sim.GetAsync("/projects/SIM_SMALL/spaces")).Status);
    }
}

// spec: polarion-simulator, "Simulated read endpoints"
public sealed class SimulatorEndpointTests
{
    [Fact] // Scenario: Work item list with fields and paging
    public async Task Work_item_list_with_fields_and_paging()
    {
        await using var sim = await Sim.StartAsync();
        var (status, body, _) = await sim.GetAsync("/projects/SIM_MEDIUM/workitems?fields[workitems]=title,status&page[size]=100&page[number]=3");
        Assert.Equal(HttpStatusCode.OK, status);
        var data = body!["data"]!.AsArray();
        Assert.Equal(100, data.Count);
        Assert.Equal("SIM_MEDIUM/SIMM-201", data[0]!["id"]!.GetValue<string>());
        Assert.Equal("SIM_MEDIUM/SIMM-300", data[99]!["id"]!.GetValue<string>());
        Assert.All(data, d => Assert.Equal(["title", "status"], d!["attributes"]!.AsObject().Select(a => a.Key)));
        Assert.Equal(SimData.RequirementCounts[SimData.Medium] + 400, body["meta"]!["totalCount"]!.GetValue<int>());
    }

    [Fact] // Scenario: Query by ID and type
    public async Task Query_by_id_and_type()
    {
        await using var sim = await Sim.StartAsync();
        var (_, body, _) = await sim.GetAsync("/projects/SIM_SMALL/workitems?query=" + Uri.EscapeDataString("type:(sysReq softwareRequirement) AND id:(SIMS-1 SIMS-2 SIMS-55)"));
        Assert.Equal(["SIM_SMALL/SIMS-1", "SIM_SMALL/SIMS-2"], body.Ids());
    }

    [Theory] // Lucene subset (design Decision 5)
    [InlineData("id:SIMS-3", 1)]
    [InlineData("id:(SIMS-1 SIMS-2) OR id:SIMS-3", 3)]
    [InlineData("type:sysReq AND NOT id:SIMS-1", 24)]
    [InlineData("(type:sysReq OR type:testCase) AND NOT type:testCase", 25)]
    [InlineData("updated:[20000101 TO 30000101]", 60)]
    [InlineData("updated:[30000101 TO *]", 0)]
    [InlineData("linkedWorkItems:SIMS-999", 1)]
    [InlineData("id:\"SIMS-4\"", 1)]
    public async Task Query_subset(string query, int expected)
    {
        await using var sim = await Sim.StartAsync();
        var (status, body, _) = await sim.GetAsync("/projects/SIM_SMALL/workitems?page[size]=1000&query=" + Uri.EscapeDataString(query));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(expected, body!["meta"]!["totalCount"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("title:brake*")]
    [InlineData("free text")]
    [InlineData("id:(SIMS-1")]
    public async Task Unsupported_query_answers_400(string query)
    {
        await using var sim = await Sim.StartAsync();
        var (status, body, _) = await sim.GetAsync("/projects/SIM_SMALL/workitems?query=" + Uri.EscapeDataString(query));
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("400", body!["errors"]![0]!["status"]!.GetValue<string>());
    }

    [Fact] // Scenario: Unknown path
    public async Task Unknown_path_answers_404_with_json_api_error()
    {
        await using var sim = await Sim.StartAsync();
        var (status, body, _) = await sim.GetAsync("/projects/SIM_SMALL/testruns");
        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("404", body!["errors"]![0]!["status"]!.GetValue<string>());
    }

    [Theory] // Scenario: Only the write token changes data
    [InlineData("POST", "/projects/SIM_SMALL/workitems/SIMS-1/linkedworkitems")]
    [InlineData("PATCH", "/projects/SIM_SMALL/workitems/SIMS-1")]
    [InlineData("DELETE", "/projects/SIM_SMALL/workitems/SIMS-1/linkedworkitems/relates_to/SIM_SMALL/SIMS-2")]
    public async Task Read_token_cannot_change_data(string method, string path)
    {
        await using var sim = await Sim.StartAsync();
        var before = (await sim.GetAsync("/projects/SIM_SMALL/workitems/SIMS-1")).Body!.ToJsonString();
        var (status, _, _) = await sim.GetAsync(path, method: new HttpMethod(method));
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal(before, (await sim.GetAsync("/projects/SIM_SMALL/workitems/SIMS-1")).Body!.ToJsonString());
    }

    [Fact] // Scenario: Unsupported change
    public async Task Change_on_another_resource_is_not_allowed()
    {
        await using var sim = await Sim.StartAsync();
        var (status, _, _) = await sim.GetAsync("/projects/SIM_SMALL", SimTokens.Write, HttpMethod.Delete);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, status);
    }

    [Fact] // Scenario: Write token changes a work item
    public async Task Write_token_patches_fields_and_links()
    {
        await using var sim = await Sim.StartAsync();
        var before = (await sim.GetAsync("/projects/SIM_SMALL/workitems/SIMS-1?fields[workitems]=title,updated")).Body!;
        using var patch = new HttpRequestMessage(HttpMethod.Patch, "projects/SIM_SMALL/workitems/SIMS-1")
        {
            Content = new StringContent("""{"data":{"type":"workitems","id":"SIM_SMALL/SIMS-1","attributes":{"title":"Changed"}}}""", System.Text.Encoding.UTF8, "application/json"),
        };
        patch.Headers.Authorization = new("Bearer", SimTokens.Write);
        Assert.Equal(HttpStatusCode.NoContent, (await sim.Http.SendAsync(patch, TestContext.Current.CancellationToken)).StatusCode);
        var after = (await sim.GetAsync("/projects/SIM_SMALL/workitems/SIMS-1?fields[workitems]=title,updated")).Body!;
        Assert.Equal("Changed", after["data"]!["attributes"]!["title"]!.GetValue<string>());
        Assert.NotEqual(before["data"]!["attributes"]!["updated"]!.GetValue<string>(), after["data"]!["attributes"]!["updated"]!.GetValue<string>());

        using var post = new HttpRequestMessage(HttpMethod.Post, "projects/SIM_SMALL/workitems/SIMS-1/linkedworkitems")
        {
            Content = new StringContent("""{"data":[{"type":"linkedworkitems","attributes":{"role":"relates_to"},"relationships":{"workItem":{"data":{"type":"workitems","id":"SIM_SMALL/SIMS-3"}}}}]}""", System.Text.Encoding.UTF8, "application/json"),
        };
        post.Headers.Authorization = new("Bearer", SimTokens.Write);
        Assert.Equal(HttpStatusCode.Created, (await sim.Http.SendAsync(post, TestContext.Current.CancellationToken)).StatusCode);
        var (deleted, _, _) = await sim.GetAsync("/projects/SIM_SMALL/workitems/SIMS-1/linkedworkitems/relates_to/SIM_SMALL/SIMS-3", SimTokens.Write, HttpMethod.Delete);
        Assert.Equal(HttpStatusCode.NoContent, deleted);
    }
}

// spec: polarion-simulator, "Token check" and "Instance variants"
public sealed class SimulatorTokenAndVariantTests
{
    [Theory] // Scenario: Wrong token
    [InlineData("pat-unknown")]
    [InlineData(null)]
    public async Task Wrong_token_answers_401(string? token)
    {
        await using var sim = await Sim.StartAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await sim.GetAsync("/projects", token)).Status);
    }

    [Fact] // Scenario: Token without access to one project
    public async Task Token_without_access_to_one_project()
    {
        await using var sim = await Sim.StartAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await sim.GetAsync("/projects/SIM_HIDDEN/workitems", SimTokens.Restricted)).Status);
        Assert.DoesNotContain("SIM_HIDDEN", (await sim.GetAsync("/projects", SimTokens.Restricted)).Body.Ids());
        Assert.Contains("SIM_HIDDEN", (await sim.GetAsync("/projects", SimTokens.Read)).Body.Ids());
    }

    [Fact] // Scenario: Instance before Polarion 2512
    public async Task Version_2410_has_no_fields_metadata_and_nothing_else_changes()
    {
        await using var old = await Sim.StartAsync(new SimVariants { Version = "2410" });
        await using var current = await Sim.StartAsync();
        const string metadata = "/projects/SIM_SMALL/actions/getFieldsMetadata?resourceType=workitems&targetType=sysReq";
        Assert.Equal(HttpStatusCode.NotFound, (await old.GetAsync(metadata)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await old.GetAsync("/actions/getFieldsMetadata?resourceType=workitems&targetType=sysReq")).Status);
        Assert.Equal(HttpStatusCode.OK, (await current.GetAsync(metadata)).Status);
        await AssertSameAsync(old, current, "/projects/SIM_SMALL/workitems?fields[workitems]=@all");
        Assert.Equal("2410", (await old.GetAsync("/projects")).Response.Headers.GetValues("X-Polarion-Version").Single());
    }

    [Fact] // Scenario: Bulk read off
    public async Task Bulk_read_off()
    {
        await using var sim = await Sim.StartAsync(new SimVariants { BulkRead = false });
        Assert.Equal(HttpStatusCode.BadRequest, (await sim.GetAsync("/projects/SIM_SMALL/workitems?query=" + Uri.EscapeDataString("id:(SIMS-1 SIMS-2)"))).Status);
        Assert.Equal(HttpStatusCode.OK, (await sim.GetAsync("/projects/SIM_SMALL/workitems?query=" + Uri.EscapeDataString("id:(SIMS-1)"))).Status);
        await using var current = await Sim.StartAsync();
        await AssertSameAsync(sim, current, "/projects/SIM_SMALL/workitems/SIMS-1");
    }

    [Fact]
    public async Task Document_list_off()
    {
        await using var sim = await Sim.StartAsync(new SimVariants { DocumentList = false });
        Assert.Equal(HttpStatusCode.NotFound, (await sim.GetAsync("/projects/SIM_SMALL/documents")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await sim.GetAsync("/projects/SIM_SMALL/spaces/_default/documents")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await sim.GetAsync("/projects/SIM_SMALL/spaces/_default/documents/SystemSpecification/parts")).Status);
        Assert.Equal(HttpStatusCode.OK, (await sim.GetAsync("/projects/SIM_SMALL/workitems")).Status);
    }

    [Fact]
    public async Task Expired_token_variant_refuses_every_token()
    {
        await using var sim = await Sim.StartAsync(new SimVariants { ExpiredToken = true });
        Assert.Equal(HttpStatusCode.Unauthorized, (await sim.GetAsync("/projects", SimTokens.Read)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await sim.GetAsync("/projects", SimTokens.Restricted)).Status);
    }

    private static async Task AssertSameAsync(Sim a, Sim b, string path) =>
        Assert.Equal(
            (await a.GetAsync(path)).Body!.ToJsonString().Replace(a.Host.BaseUrl, "", StringComparison.Ordinal),
            (await b.GetAsync(path)).Body!.ToJsonString().Replace(b.Host.BaseUrl, "", StringComparison.Ordinal));
}

// spec: polarion-simulator, "Control endpoint" and "Faults on demand"
public sealed class SimulatorControlTests
{
    [Theory] // Scenario: Missing control key
    [InlineData(null)]
    [InlineData("wrong")]
    public async Task Missing_control_key_answers_403_and_changes_nothing(string? key)
    {
        await using var sim = await Sim.StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, sim.Host.ControlUrl + "/faults") { Content = JsonContent.Create(new { pathPattern = "*", count = 1, status = 503 }) };
        if (key is not null)
        {
            request.Headers.Add(SimulatorHost.ControlHeader, key);
        }

        using var response = await sim.Http.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sim.GetAsync("/projects")).Status);
    }

    [Fact] // Scenario: 429 once with Retry-After
    public async Task Status_429_once_with_retry_after()
    {
        await using var sim = await Sim.StartAsync();
        Assert.Equal(HttpStatusCode.NoContent, await sim.FaultAsync(new { pathPattern = "/projects/SIM_SMALL/workitems", count = 1, status = 429, retryAfter = 1 }));
        var (first, body, response) = await sim.GetAsync("/projects/SIM_SMALL/workitems");
        Assert.Equal(HttpStatusCode.TooManyRequests, first);
        Assert.Equal(TimeSpan.FromSeconds(1), response.Headers.RetryAfter!.Delta);
        Assert.Equal("429", body!["errors"]![0]!["status"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.OK, (await sim.GetAsync("/projects/SIM_SMALL/workitems")).Status);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(500)]
    [InlineData(503)]
    public async Task Status_faults_match_by_pattern_and_count(int status)
    {
        await using var sim = await Sim.StartAsync();
        await sim.FaultAsync(new { pathPattern = "/projects/*/workitems*", count = 2, status });
        Assert.Equal(HttpStatusCode.OK, (await sim.GetAsync("/projects")).Status);
        Assert.Equal((HttpStatusCode)status, (await sim.GetAsync("/projects/SIM_SMALL/workitems")).Status);
        Assert.Equal((HttpStatusCode)status, (await sim.GetAsync("/projects/SIM_MEDIUM/workitems/SIMM-1")).Status);
        Assert.Equal(HttpStatusCode.OK, (await sim.GetAsync("/projects/SIM_SMALL/workitems")).Status);
    }

    [Fact]
    public async Task Short_delay_then_normal_answer()
    {
        await using var sim = await Sim.StartAsync();
        await sim.FaultAsync(new { pathPattern = "/projects", count = 1, delayMs = 400 });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(HttpStatusCode.OK, (await sim.GetAsync("/projects")).Status);
        Assert.True(watch.ElapsedMilliseconds >= 380, $"answered after {watch.ElapsedMilliseconds} ms");
    }

    [Fact, Trait("Set", "Full")] // Scenario: Slow answer
    public async Task Slow_answer_after_35_seconds()
    {
        await using var sim = await Sim.StartAsync();
        sim.Http.Timeout = TimeSpan.FromSeconds(60);
        await sim.FaultAsync(new { pathPattern = "/projects", count = 1, delayMs = 35_000 });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(HttpStatusCode.OK, (await sim.GetAsync("/projects")).Status);
        Assert.True(watch.Elapsed >= TimeSpan.FromSeconds(35), $"answered after {watch.Elapsed}");
    }

    [Fact] // Scenario: Dropped connection
    public async Task Dropped_connection_has_no_http_answer()
    {
        await using var sim = await Sim.StartAsync();
        await sim.FaultAsync(new { pathPattern = "/projects", count = 1, drop = true });
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => sim.GetAsync("/projects"));
        Assert.Equal(HttpStatusCode.OK, (await sim.GetAsync("/projects")).Status);
    }

    [Fact]
    public async Task Faults_can_be_reset_and_need_an_effect()
    {
        await using var sim = await Sim.StartAsync();
        Assert.Equal(HttpStatusCode.BadRequest, await sim.FaultAsync(new { pathPattern = "*", count = 1 }));
        await sim.FaultAsync(new { pathPattern = "*", count = 5, status = 503 });
        Assert.Equal(HttpStatusCode.NoContent, await sim.ControlAsync(HttpMethod.Delete, "/faults"));
        Assert.Equal(HttpStatusCode.OK, (await sim.GetAsync("/projects")).Status);
    }

    [Fact] // Scenario: Request log
    public async Task Request_log_has_method_path_and_query_without_authorization()
    {
        await using var sim = await Sim.StartAsync();
        await sim.GetAsync("/projects?page[size]=1");
        await sim.GetAsync("/projects/SIM_SMALL/workitems/SIMS-1", method: HttpMethod.Patch);
        var log = await sim.RequestLogAsync();
        Assert.Equal("""[{"method":"GET","path":"/projects","query":"page[size]=1"},{"method":"PATCH","path":"/projects/SIM_SMALL/workitems/SIMS-1","query":""}]""", log.ToJsonString());
        Assert.DoesNotContain(SimTokens.Read, log.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, await sim.ControlAsync(HttpMethod.Delete, "/requests"));
        Assert.Empty(await sim.RequestLogAsync());
    }
}

// spec: contract-tests, "Simulator answers follow the contract"
public sealed class SimulatorContractTests
{
    public static TheoryData<string> Variants() => ["default", "version=2410", "bulkRead=off", "documentList=off", "expiredToken=on"];

    [Theory]
    [MemberData(nameof(Variants))]
    public async Task Simulator_answers_follow_the_contract(string variant)
    {
        await using var sim = await Sim.StartAsync(variant == "default" ? null : SimVariants.Parse([variant]));
        var schema = ContractSchema.Load();
        string[] paths =
        [
            "/projects", "/projects?page[size]=1000", "/projects/SIM_SMALL", "/projects/NOPE",
            "/projects/SIM_SMALL/workitems?fields[workitems]=@all&page[size]=60",
            "/projects/SIM_SMALL/workitems?fields[workitems]=@basic",
            "/projects/SIM_SMALL/workitems?query=" + Uri.EscapeDataString("id:(SIMS-1 SIMS-2)"),
            "/projects/SIM_SMALL/workitems?query=" + Uri.EscapeDataString("title:x*"),
            "/projects/SIM_MEDIUM/workitems?fields[workitems]=id,customerRef,safetyRelevant,linkedWorkItems,author",
            "/projects/SIM_SMALL/workitems/SIMS-1?fields[workitems]=@all", $"/projects/SIM_SMALL/workitems/{SimData.DeletedId}",
            "/projects/SIM_SMALL/workitems/SIMS-4/linkedworkitems", "/projects/SIM_SMALL/workitems/SIMS-60/linkedworkitems",
            "/projects/SIM_SMALL/workitems/fields/type/actions/getAvailableOptions",
            "/projects/SIM_SMALL/workitems/fields/linkedWorkItems/actions/getAvailableOptions",
            "/projects/SIM_SMALL/workitems/fields/asil/actions/getAvailableOptions",
            "/projects/SIM_SMALL/workitems/fields/title/actions/getAvailableOptions",
            "/projects/SIM_SMALL/actions/getFieldsMetadata?resourceType=workitems&targetType=sysReq",
            "/projects/SIM_MEDIUM/actions/getFieldsMetadata?resourceType=workitems&targetType=customerRequirement",
            "/actions/getFieldsMetadata?resourceType=workitems&targetType=sysReq",
            "/projects/SIM_SMALL/documents", "/projects/SIM_MEDIUM/spaces/_default/documents", "/projects/SIM_SMALL/spaces/Nope/documents",
            "/projects/SIM_SMALL/spaces/_default/documents/SystemSpecification/parts",
            "/projects/SIM_SMALL/spaces/_default/documents/Nope/parts",
        ];
        var problems = new List<string>();
        var statuses = new HashSet<HttpStatusCode>();
        foreach (var path in paths)
        {
            var endpoint = ContractSchema.EndpointOf(path) ?? throw new InvalidOperationException($"{path} has no endpoint");
            var (status, body, _) = await sim.GetAsync(path);
            statuses.Add(status);
            problems.AddRange(schema.Validate(endpoint, (int)status, body).Select(p => $"{variant} {endpoint} ({(int)status}): {p}"));
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems));
        if (variant == "expiredToken=on")
        {
            Assert.Equal([HttpStatusCode.Unauthorized], statuses);
        }
        else
        {
            Assert.Contains(HttpStatusCode.OK, statuses);
            Assert.Contains(HttpStatusCode.NotFound, statuses);
            Assert.Contains(HttpStatusCode.BadRequest, statuses);
        }
    }
}
