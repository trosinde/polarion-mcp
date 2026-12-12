using System.Text.Json.Nodes;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Tests;

/// <summary>
/// Optional live read-only check against a real Polarion. Opt in with POLARION_SPIKE_URL (any URL
/// of the server, also a project URL), POLARION_SPIKE_TOKEN and POLARION_SPIKE_PROJECT.
/// Adds the connection the way a user does, then calls every listed read tool: a listed tool
/// must work. Only GET requests may leave the process. The report goes to the test output and
/// to polarion-live-report.txt in the temp folder.
/// </summary>
public sealed class LivePolarionTests
{
    [Fact]
    public async Task Every_listed_tool_works_against_the_live_server()
    {
        var token = LiveSettings.Token;
        Assert.SkipWhen(token is null || LiveSettings.Url is null || LiveSettings.Project is null, LiveSettings.SkipReason);
        var project = LiveSettings.Project!;
        var url = LiveSettings.Url!;
        var ct = TestContext.Current.CancellationToken;
        var report = new List<string>();
        void Log(FormattableString line) => report.Add(FormattableString.Invariant(line));

        using var h = new Harness(PolarionClientFactory.DefaultHandler());
        var added = await new ConnectionService(h.Store, h.Clients).AddAsync("LIVE", url, token!, null, ct, [project]);
        Log($"connection add: ok={added.Ok} {string.Join(" | ", added.Errors.Concat(added.Warnings))}");
        Assert.True(added.Ok, string.Join(" | ", added.Errors));
        foreach (var line in ConnectionService.ReportLines(added.Connection!, DateOnly.FromDateTime(DateTime.Today)))
        {
            report.Add(line);
        }

        var executor = h.Executor();
        var listed = executor.VisibleTools().Select(t => t.Tool).ToList();
        Log($"listed tools: {string.Join(", ", listed.Select(t => t.Name))}");

        var failures = new List<string>();
        string[] ids = [];
        foreach (var write in listed.Where(t => t.IsWrite))
        {
            Log($"{write.Name,-34} NOT CALLED (write tool, read-only check)");
        }

        foreach (var tool in listed.Where(t => !t.IsWrite).OrderBy(t => t.Name is "polarion_get_requirements" or "polarion_get_links"))
        {
            (string, object)[] args = tool.Name switch
            {
                "polarion_list_projects" => [],
                "polarion_ping" => [],
                "polarion_list_requirement_ids" => [("project", project)],
                "polarion_get_requirements" or "polarion_get_links" => [("project", project), ("ids", ids)],
                _ => [("project", project)],
            };
            if (args.Any(a => a.Item1 == "ids") && ids.Length == 0)
            {
                Log($"{tool.Name,-34} SKIPPED (no requirement IDs in {project})");
                continue;
            }

            var r = await executor.ExecuteAsync(tool.Name, Args.Of(args), "live", ct);
            Log($"{tool.Name,-34} {(r.IsError ? "ERROR" : "ok")}  {Short(r.Text)}");
            if (r.IsError || (tool.Name == "polarion_ping" && !r.Text.Contains("\"state\":\"OK\"", StringComparison.Ordinal)))
            {
                failures.Add($"{tool.Name}: {r.Text}");
            }
            else if (tool.Name == "polarion_list_requirement_ids")
            {
                ids = JsonNode.Parse(r.Text)?["ids"]?.AsArray().Select(n => n!.GetValue<string>()).Take(3).ToArray() ?? [];
            }
        }

        var nonGet = h.Observer.Requests.Where(q => q.Method != HttpMethod.Get).ToList();
        Log($"requests: {h.Observer.Requests.Count}, non-GET: {nonGet.Count}");

        var text = string.Join(Environment.NewLine, report);
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "polarion-live-report.txt"), text, ct);

        Assert.Empty(nonGet);
        Assert.True(failures.Count == 0, "Listed but not working:\n" + string.Join("\n", failures));
    }

    private static string Short(string text)
    {
        var oneLine = text.ReplaceLineEndings(" ");
        return oneLine.Length <= 220 ? oneLine : oneLine[..220] + " …";
    }
}
