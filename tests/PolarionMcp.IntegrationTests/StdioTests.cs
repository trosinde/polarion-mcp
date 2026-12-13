using System.Text.Json.Nodes;
using PolarionSimulator;

namespace PolarionMcp.IntegrationTests;

internal static class Args
{
    public static JsonObject Of(params (string Name, JsonNode? Value)[] values)
    {
        var o = new JsonObject();
        foreach (var (name, value) in values)
        {
            o[name] = value;
        }

        return o;
    }

    public static JsonArray Array(IEnumerable<string> values) => [.. values.Select(v => (JsonNode?)JsonValue.Create(v))];

    public static List<string> Strings(JsonNode? array) => array is JsonArray a ? [.. a.Select(x => x!.GetValue<string>())] : [];

    public static IEnumerable<string> Range(string prefix, int from, int count) => Enumerable.Range(from, count).Select(i => $"{prefix}-{i}");
}

// spec: integration-tests, "Tools called over stdio"
public sealed class StdioToolTests
{
    [Fact]
    public Task Every_listed_tool_is_called() => McpSession.RunAsync(async s =>
    {
        var small = SimData.Small;

        // Per tool: arguments for a successful call and arguments for a call that ends in an error result.
        var calls = new Dictionary<string, (Func<Task<JsonNode>> Ok, Func<Task<string>> Error)>
        {
            ["polarion_list_projects"] = (
                () => s.CallOkAsync("polarion_list_projects"),
                () => WithBrokenConnectionsFileAsync(s, () => s.CallErrorAsync("polarion_list_projects"))),
            ["polarion_ping"] = (
                () => s.CallOkAsync("polarion_ping"),
                () => s.CallErrorAsync("polarion_ping", Args.Of(("connection", "NOPE")))),
            ["polarion_list_documents"] = (
                () => s.CallOkAsync("polarion_list_documents", Args.Of(("project", small))),
                () => s.CallErrorAsync("polarion_list_documents", Args.Of(("project", "NOPE")))),
            ["polarion_list_fields"] = (
                () => s.CallOkAsync("polarion_list_fields", Args.Of(("project", small), ("type", "sysReq"))),
                () => s.CallErrorAsync("polarion_list_fields", Args.Of(("project", small), ("type", "testCase")))),
            ["polarion_list_requirement_ids"] = (
                () => s.CallOkAsync("polarion_list_requirement_ids", Args.Of(("project", small))),
                () => s.CallErrorAsync("polarion_list_requirement_ids", Args.Of(("project", small), ("query", "title:~fuzzy")))),
            ["polarion_get_requirements"] = (
                () => s.CallOkAsync("polarion_get_requirements", Args.Of(("project", small), ("ids", Args.Array(["SIMS-1", "SIMS-2"])))),
                () => s.CallErrorAsync("polarion_get_requirements", Args.Of(("project", small)))),
            ["polarion_get_links"] = (
                () => s.CallOkAsync("polarion_get_links", Args.Of(("project", small), ("ids", Args.Array(["SIMS-1"])))),
                () => s.CallErrorAsync("polarion_get_links", Args.Of(("project", small), ("ids", Args.Array(["SIMS-1"])), ("direction", "sideways")))),
        };

        var listed = await s.ToolNamesAsync();
        Assert.Equal(calls.Keys.Order(StringComparer.Ordinal), listed.Order(StringComparer.Ordinal));
        foreach (var name in listed)
        {
            var (ok, error) = calls[name];
            await ok();
            Assert.False(string.IsNullOrWhiteSpace(await error()), $"{name}: empty error text");
        }

        // The server is still answering after every error.
        await s.CallOkAsync("polarion_list_projects");
    });

    // spec: integration-tests, "Staged reading"
    [Fact]
    public Task Staged_reading_returns_every_requirement_once() => McpSession.RunAsync(async s =>
    {
        var project = SimData.Medium;
        var ids = new List<string>();
        string? cursor = null;
        do
        {
            var args = Args.Of(("project", project));
            if (cursor is not null)
            {
                args["cursor"] = cursor;
            }

            var page = await s.CallOkAsync("polarion_list_requirement_ids", args);
            Assert.Equal(2000, page["total"]!.GetValue<int>());
            ids.AddRange(Args.Strings(page["ids"]));
            cursor = page["more"]!.GetValue<bool>() ? page["nextCursor"]!.GetValue<string>() : null;
        }
        while (cursor is not null);

        Assert.Equal(2000, ids.Count);
        Assert.Equal(2000, ids.Distinct().Count());

        var read = new Dictionary<string, JsonNode>();
        foreach (var package in ids.Chunk(200))
        {
            var pending = package.ToList();
            while (pending.Count > 0)
            {
                var result = await s.CallOkAsync("polarion_get_requirements", Args.Of(("project", project), ("ids", Args.Array(pending)), ("fields", Args.Array(["title", "status", "customerRef"]))));
                foreach (var r in result["requirements"]!.AsArray())
                {
                    Assert.True(read.TryAdd(r!["id"]!.GetValue<string>(), r), $"{r!["id"]} returned twice");
                }

                pending = Args.Strings(result["remainingIds"]);
            }
        }

        Assert.Equal(ids.Order(), read.Keys.Order());
        Assert.All(read.Values, r =>
        {
            Assert.False(string.IsNullOrEmpty(r["title"]?.GetValue<string>()));
            Assert.NotNull(r["status"]);
            Assert.Null(r["description"]);
        });

        var linked = new HashSet<string>();
        foreach (var package in ids.Chunk(200))
        {
            var pending = package.ToList();
            while (pending.Count > 0)
            {
                var result = await s.CallOkAsync("polarion_get_links", Args.Of(("project", project), ("ids", Args.Array(pending))));
                foreach (var r in result["requirements"]!.AsArray())
                {
                    Assert.True(linked.Add(r!["id"]!.GetValue<string>()), $"{r!["id"]} returned twice");
                }

                pending = Args.Strings(result["remainingIds"]);
            }
        }

        Assert.Equal(2000, linked.Count);
    });

    internal static async Task<string> WithBrokenConnectionsFileAsync(McpSession s, Func<Task<string>> call)
    {
        var file = Path.Combine(s.DataRoot, "connections.json");
        var content = await File.ReadAllTextAsync(file, McpSession.Ct);
        await File.WriteAllTextAsync(file, "{ broken", McpSession.Ct);
        try
        {
            return await call();
        }
        finally
        {
            await File.WriteAllTextAsync(file, content, McpSession.Ct);
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(1));
        }
    }
}

// spec: integration-tests, "Detection and variants end to end"
public sealed class StdioVariantTests
{
    [Fact]
    public Task Instance_before_polarion_2512() => McpSession.RunAsync(async s =>
    {
        var fields = await s.CallOkAsync("polarion_list_fields", Args.Of(("project", SimData.Small), ("type", "sysReq")));
        Assert.StartsWith("sample of", fields["source"]!.GetValue<string>(), StringComparison.Ordinal);
        var ids = fields["fields"]!.AsArray().Select(f => f!["id"]!.GetValue<string>()).ToList();
        Assert.Contains("title", ids);
        Assert.Contains("asil", ids);
    }, new SimVariants { Version = "2410" });

    [Fact]
    public Task Fields_metadata_from_2512() => McpSession.RunAsync(async s =>
    {
        var fields = await s.CallOkAsync("polarion_list_fields", Args.Of(("project", SimData.Small), ("type", "sysReq")));
        Assert.Equal("fields metadata", fields["source"]!.GetValue<string>());
        var asil = fields["fields"]!.AsArray().Single(f => f!["id"]!.GetValue<string>() == "asil")!;
        Assert.Equal("custom", asil["kind"]!.GetValue<string>());
        Assert.NotEmpty(asil["allowedValues"]!.AsArray());
    });

    [Fact]
    public Task Bulk_read_off() => McpSession.RunAsync(async s =>
    {
        var ids = Args.Range("SIMS", 1, 20).ToList();
        var result = await s.CallOkAsync("polarion_get_requirements", Args.Of(("project", SimData.Small), ("ids", Args.Array(ids))));
        Assert.Equal(ids.Order(), result["requirements"]!.AsArray().Select(r => r!["id"]!.GetValue<string>()).Order());
    }, new SimVariants { BulkRead = false });

    [Fact]
    public Task Document_list_off() => McpSession.RunAsync(async s =>
    {
        Assert.DoesNotContain("polarion_list_documents", await s.ToolNamesAsync());
        await s.CallOkAsync("polarion_list_requirement_ids", Args.Of(("project", SimData.Small)));
    }, new SimVariants { DocumentList = false });

    [Fact]
    public Task Outline_over_stdio() => McpSession.RunAsync(async s =>
    {
        var page = await s.CallOkAsync("polarion_list_requirement_ids", Args.Of(("project", SimData.Small), ("document", "Software/SoftwareRequirements"), ("outline", true)));
        Assert.Equal(20, page["total"]!.GetValue<int>());
        var items = page["ids"]!.AsArray();
        Assert.Equal("Software Requirements", items[0]!["heading"]!.GetValue<string>());
        Assert.Equal(1, items[0]!["level"]!.GetValue<int>());
        Assert.Equal("Chapter 1", items[1]!["heading"]!.GetValue<string>());
        Assert.Equal(2, items[1]!["level"]!.GetValue<int>());
        Assert.Equal("SIMS-31", items[2]!.GetValue<string>());
        Assert.Equal(23, items.Count);
    });

    [Fact]
    public Task Document_list_on() => McpSession.RunAsync(async s =>
    {
        var docs = await s.CallOkAsync("polarion_list_documents", Args.Of(("project", SimData.Small)));
        var names = docs["documents"]!.AsArray().Select(d => $"{d!["space"]}/{d["id"]}").ToList();
        Assert.Equal(["Software/SoftwareRequirements", "_default/SystemSpecification"], names.Order(StringComparer.Ordinal));
        var inDoc = await s.CallOkAsync("polarion_list_requirement_ids", Args.Of(("project", SimData.Small), ("document", "Software/SoftwareRequirements")));
        Assert.Equal(20, inDoc["total"]!.GetValue<int>());
    });

    [Fact]
    public Task Requirement_types_per_project() => McpSession.RunAsync(async s =>
    {
        Assert.Contains($"- {SimData.Small} = Simulated small project ({McpSession.ConnectionName}) – requirement types: softwareRequirement, sysReq", s.Instructions, StringComparison.Ordinal);
        Assert.Contains($"- {SimData.Medium} = Simulated medium project ({McpSession.ConnectionName}) – requirement types: customerRequirement", s.Instructions, StringComparison.Ordinal);

        var page = await s.CallOkAsync("polarion_list_requirement_ids", Args.Of(("project", SimData.Small)));
        Assert.Equal(50, page["total"]!.GetValue<int>());
        var ids = Args.Strings(page["ids"]);
        var read = await s.CallOkAsync("polarion_get_requirements", Args.Of(("project", SimData.Small), ("ids", Args.Array(ids)), ("fields", Args.Array(["type"]))));
        var types = read["requirements"]!.AsArray().Select(r => r!["type"]!.GetValue<string>()).Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["softwareRequirement", "sysReq"], types);
    });

    [Fact]
    public Task Restricted_token() => McpSession.RunAsync(async s =>
    {
        var projects = await s.CallOkAsync("polarion_list_projects");
        var ids = projects["connections"]!.AsArray().SelectMany(c => c!["projects"]!.AsArray()).Select(p => p!["id"]!.GetValue<string>()).ToList();
        Assert.Contains(SimData.Small, ids);
        Assert.DoesNotContain(SimData.Hidden, ids);

        var links = await s.CallOkAsync("polarion_get_links", Args.Of(("project", SimData.Small), ("ids", Args.Array(["SIMS-4"]))));
        var shown = links["requirements"]!.AsArray().Single()!["links"]!.AsArray();
        Assert.DoesNotContain(shown, l => l!["project"]?.GetValue<string>() == SimData.Hidden);
        Assert.Contains(Args.Strings(links["notes"]), n => n.StartsWith(SimData.Hidden, StringComparison.Ordinal) && n.Contains("no read access", StringComparison.Ordinal));
    }, token: SimTokens.Restricted);
}

// spec: integration-tests, "Faults end to end"
public sealed class StdioFaultTests
{
    private static JsonObject SmallIds() => Args.Of(("project", SimData.Small));

    [Fact]
    public Task Status_429_once() => McpSession.RunAsync(async s =>
    {
        s.Sim.Host.SetFault(new SimFault { PathPattern = "/projects/SIM_SMALL/workitems", Count = 1, Status = 429, RetryAfter = 1 });
        var page = await s.CallOkAsync("polarion_list_requirement_ids", SmallIds());
        Assert.Equal(50, page["total"]!.GetValue<int>());
    });

    [Fact]
    public Task Status_503_twice() => McpSession.RunAsync(async s =>
    {
        s.Sim.Host.SetFault(new SimFault { PathPattern = "/projects/SIM_SMALL/workitems", Count = 2, Status = 503 });
        Assert.Contains("503 Polarion unavailable – try again later", await s.CallErrorAsync("polarion_list_requirement_ids", SmallIds()), StringComparison.Ordinal);
        await s.CallOkAsync("polarion_list_requirement_ids", SmallIds());
    });

    [Fact]
    public Task Expired_token() => McpSession.RunAsync(async s =>
    {
        Assert.Contains("401 Token expired or invalid", await s.CallErrorAsync("polarion_list_requirement_ids", SmallIds()), StringComparison.Ordinal);
    }, new SimVariants { ExpiredToken = true });

    [Fact]
    public Task Dropped_connection() => McpSession.RunAsync(async s =>
    {
        s.Sim.Host.SetFault(new SimFault { PathPattern = "/projects/SIM_SMALL/workitems", Count = 1, Drop = true });
        Assert.Contains("Server unreachable", await s.CallErrorAsync("polarion_list_requirement_ids", SmallIds()), StringComparison.Ordinal);
        await s.CallOkAsync("polarion_list_requirement_ids", SmallIds());
    });

    // Full set: beyond the 30 s call timeout of the server.
    [Fact]
    [Trait("Set", "Full")]
    public Task Slow_answer() => McpSession.RunAsync(async s =>
    {
        s.Sim.Host.SetFault(new SimFault { PathPattern = "/projects/SIM_SMALL/workitems", Count = 1, DelayMs = 35_000 });
        Assert.Contains("Polarion did not answer within 30 s", await s.CallErrorAsync("polarion_list_requirement_ids", SmallIds()), StringComparison.Ordinal);
    });
}

// spec: integration-tests, "Nothing secret, nothing written"
public sealed class StdioSecretTests
{
    [Fact]
    public async Task Nothing_secret_nothing_written()
    {
        await using var s = await McpSession.StartAsync();
        await s.CallOkAsync("polarion_ping");
        await s.CallOkAsync("polarion_list_requirement_ids", Args.Of(("project", SimData.Small)));
        s.Sim.Host.SetFault(new SimFault { PathPattern = "/projects/SIM_SMALL/workitems", Count = 1, Status = 400 });
        await s.CallErrorAsync("polarion_list_requirement_ids", Args.Of(("project", SimData.Small)));
        await s.CallErrorAsync("polarion_get_requirements", Args.Of(("project", "SIM_UNKNOWN"), ("ids", Args.Array(["X-1"]))));
        await s.AssertNothingSecretNothingWrittenAsync();
        Assert.NotEmpty(s.Sim.Host.Requests);
    }
}

// spec: integration-tests, "Fast set and full set"
public sealed class StdioFullSetTests
{
    [Fact]
    [Trait("Set", "Full")]
    public Task Large_project() => McpSession.RunAsync(async s =>
    {
        var ids = new List<string>();
        string? cursor = null;
        do
        {
            var args = Args.Of(("project", SimData.Large));
            if (cursor is not null)
            {
                args["cursor"] = cursor;
            }

            var page = await s.CallOkAsync("polarion_list_requirement_ids", args);
            ids.AddRange(Args.Strings(page["ids"]));
            cursor = page["more"]!.GetValue<bool>() ? page["nextCursor"]!.GetValue<string>() : null;
        }
        while (cursor is not null);

        Assert.Equal(10_000, ids.Count);
        Assert.Equal(10_000, ids.Distinct().Count());
    });

    public static TheoryData<string> Variants() => ["version=2410", "bulkRead=off", "documentList=off", "expiredToken=on"];

    [Theory]
    [Trait("Set", "Full")]
    [MemberData(nameof(Variants))]
    public Task Every_tool_in_every_variant(string variant) => McpSession.RunAsync(async s =>
    {
        var expired = s.Sim.Host.Variants.ExpiredToken;
        foreach (var tool in await s.ToolNamesAsync())
        {
            var args = tool switch
            {
                "polarion_list_projects" or "polarion_ping" => null,
                "polarion_get_requirements" or "polarion_get_links" => Args.Of(("project", SimData.Small), ("ids", Args.Array(Args.Range("SIMS", 1, 20)))),
                _ => Args.Of(("project", SimData.Small)),
            };
            if (expired && tool == "polarion_ping")
            {
                // Ping succeeds and reports the state per connection.
                var ping = await s.CallOkAsync(tool, args);
                Assert.Equal("401 Token expired or invalid", ping["connections"]![0]!["state"]!.GetValue<string>());
            }
            else if (expired && tool != "polarion_list_projects")
            {
                Assert.False(string.IsNullOrEmpty(await s.CallErrorAsync(tool, args)));
            }
            else
            {
                await s.CallOkAsync(tool, args);
            }
        }
    }, SimVariants.Parse([variant]));
}
