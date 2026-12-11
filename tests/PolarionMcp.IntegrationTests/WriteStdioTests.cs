using System.Text.Json.Nodes;
using PolarionMcp.Core;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Permissions;
using PolarionSimulator;

namespace PolarionMcp.IntegrationTests;

// spec: write-fields, "End to end over stdio"; integration-tests
public sealed class WriteStdioTests
{
    /// <summary>Write switch on for one project, write group Allowed (no Manager runs in the tests).</summary>
    internal static void EnableWriting(McpSession s, string project)
    {
        var paths = new AppPaths(s.DataRoot);
        new ConnectionStore(paths, SecretProtectors.CreateDefault()).Update(doc =>
        {
            foreach (var p in doc.Connections.SelectMany(c => c.Projects).Where(p => p.Id == project))
            {
                p.WriteEnabled = true;
            }
        });
        var permissions = new PermissionStore(paths);
        var settings = permissions.Get();
        settings.Global.Groups[ToolGroup.WriteRequirements] = PermissionMode.Allowed;
        permissions.Save(settings);
    }

    [Fact]
    public async Task Fields_change_with_preview_over_stdio()
    {
        await using var s = await McpSession.StartAsync(token: SimTokens.Write);
        Assert.DoesNotContain("polarion_update_fields", await s.ToolNamesAsync());
        EnableWriting(s, SimData.Small);
        await Eventually(async () => (await s.ToolNamesAsync()).Contains("polarion_update_fields"));

        var read = await s.CallOkAsync("polarion_get_requirements",
            Args.Of(("project", SimData.Small), ("ids", Args.Array(["SIMS-1", "SIMS-2"])), ("fields", Args.Array(["status", "updated"]))));
        var changes = new JsonArray(read["requirements"]!.AsArray().Select(i => (JsonNode?)new JsonObject
        {
            ["id"] = i!["id"]!.GetValue<string>(),
            ["updated"] = i["updated"]!.GetValue<string>(),
            ["fields"] = new JsonObject { ["status"] = "rejected", ["title"] = "Changed by the integration test" },
        }).ToArray());

        var preview = await s.CallOkAsync("polarion_update_fields", Args.Of(("project", SimData.Small), ("changes", changes.DeepClone())));
        Assert.NotEmpty(preview["changes"]!.AsArray());
        var applied = await s.CallOkAsync("polarion_update_fields", Args.Of(("project", SimData.Small), ("changes", changes.DeepClone()),
            ("dryRun", false), ("previewId", preview["previewId"]!.DeepClone())));
        Assert.Equal(["SIMS-1", "SIMS-2"], Args.Strings(applied["updated"]));
        Assert.StartsWith("w-", applied["jobId"]!.GetValue<string>(), StringComparison.Ordinal);

        var after = await s.CallOkAsync("polarion_get_requirements",
            Args.Of(("project", SimData.Small), ("ids", Args.Array(["SIMS-1"])), ("fields", Args.Array(["status", "title"]))));
        Assert.Equal("rejected", after["requirements"]![0]!["status"]!.GetValue<string>());

        // The same changes again: both were read before the change, so both are skipped now.
        var stale = await s.CallOkAsync("polarion_update_fields", Args.Of(("project", SimData.Small), ("changes", changes.DeepClone()), ("dryRun", true)));
        Assert.Equal(2, stale["skipped"]!.AsArray().Count);

        var methods = s.Sim.Host.Requests.Select(r => r.Method).Where(m => m != "GET").Distinct().ToList();
        Assert.Equal(["PATCH"], methods);
        Assert.DoesNotContain("Changed by the integration test",
            string.Concat(Directory.EnumerateFiles(Path.Combine(s.DataRoot, "logs")).Select(File.ReadAllText)), StringComparison.Ordinal);
    }

    private static async Task Eventually(Func<Task<bool>> condition)
    {
        for (var i = 0; i < 50; i++)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.Fail("condition not met within 5 s");
    }
}
