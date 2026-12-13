using System.Text.Json.Nodes;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Polarion;
using PolarionMcp.Core.Tools;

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
        await File.WriteAllTextAsync(Path.Join(Path.GetTempPath(), "polarion-live-report.txt"), text, ct);

        Assert.Empty(nonGet);
        Assert.True(failures.Count == 0, "Listed but not working:\n" + string.Join("\n", failures));
    }

    /// <summary>
    /// Spike for change add-document-order (design D4): how does this server deliver the chapters of a
    /// document – as document parts of type "heading", or as work items of type "heading"? Reads the
    /// parts of up to POLARION_SPIKE_DOCUMENTS documents (default 3; or only POLARION_SPIKE_DOCUMENT =
    /// space/ID) and reports counts only: part types, heading levels and the types of the referenced
    /// work items. No titles or texts. GET only. Report: polarion-document-spike.txt in the temp folder.
    /// </summary>
    [Fact]
    public async Task Spike_how_documents_deliver_headings()
    {
        var token = LiveSettings.Token;
        Assert.SkipWhen(token is null || LiveSettings.Url is null || LiveSettings.Project is null, LiveSettings.SkipReason);
        var project = LiveSettings.Project!;
        var ct = TestContext.Current.CancellationToken;
        var report = new List<string>();
        void Log(FormattableString line) => report.Add(FormattableString.Invariant(line));

        using var h = new Harness(PolarionClientFactory.DefaultHandler());
        var added = await new ConnectionService(h.Store, h.Clients).AddAsync("LIVE", LiveSettings.Url!, token!, null, ct, [project]);
        Assert.True(added.Ok, string.Join(" | ", added.Errors));
        var connection = added.Connection!;
        var client = h.Clients.Create(connection, h.Store.ReadToken(connection));

        var documents = new List<(string Space, string Id)>();
        if (Environment.GetEnvironmentVariable("POLARION_SPIKE_DOCUMENT") is { Length: > 0 } one)
        {
            var slash = one.IndexOf('/', StringComparison.Ordinal);
            documents.Add(slash > 0 ? (one[..slash], one[(slash + 1)..]) : (PolarionPaths.DefaultSpace, one));
        }
        else
        {
            var r = await h.Executor().ExecuteAsync("polarion_list_documents", Args.Of(("project", project)), "live", ct);
            Assert.False(r.IsError, r.Text);
            var max = int.TryParse(Environment.GetEnvironmentVariable("POLARION_SPIKE_DOCUMENTS"), out var n) && n > 0 ? n : 3;
            documents.AddRange((JsonNode.Parse(r.Text)?["documents"]?.AsArray() ?? [])
                .Select(d => (d!["space"]!.GetValue<string>(), d["id"]!.GetValue<string>())).Take(max));
        }

        Log($"project {project}: {documents.Count} document(s) checked");
        var headingParts = 0;
        var headingWorkItems = 0;
        for (var i = 0; i < documents.Count; i++)
        {
            var (space, doc) = documents[i];
            var parts = await client.GetAllAsync(PolarionPaths.DocumentParts(project, space, doc), RequirementTools.MaxDocumentParts, ct, RequirementTools.PartFields);
            var partTypes = parts.Items.GroupBy(pt => CapabilityDetector.Attr(pt, "type") ?? "(none)")
                .Select(g => $"{g.Key}={g.Count()}");
            var levels = parts.Items.Where(pt => CapabilityDetector.Attr(pt, "type") == "heading")
                .GroupBy(pt => System.Text.RegularExpressions.Regex.Match(CapabilityDetector.Attr(pt, "content") ?? "", @"<h([1-6])[\s>]", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value : "?")
                .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"L{g.Key}={g.Count()}");
            headingParts += parts.Items.Count(pt => CapabilityDetector.Attr(pt, "type") == "heading");

            var ids = parts.Items
                .Select(pt => pt.TryGetProperty("relationships", out var rel) && rel.TryGetProperty("workItem", out var wi) && wi.TryGetProperty("data", out var d)
                    ? CapabilityDetector.Str(d, "id") : null)
                .OfType<string>().Where(id => id.StartsWith(project + "/", StringComparison.OrdinalIgnoreCase))
                .Select(WorkItemReader.ShortId).Distinct(StringComparer.Ordinal).ToList();
            var types = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var chunk in ids.Chunk(WorkItemReader.IdsPerQuery))
            {
                var page = await client.GetAllAsync(
                    $"{PolarionPaths.WorkItems(project)}?query={Uri.EscapeDataString(RequirementScope.IdTerm(chunk))}&{WorkItemReader.FieldsParam(["type"])}", chunk.Length, ct);
                foreach (var item in page.Items)
                {
                    var type = CapabilityDetector.Attr(item, "type") ?? "(none)";
                    types[type] = types.GetValueOrDefault(type) + 1;
                }
            }

            headingWorkItems += types.Where(t => t.Key.Contains("heading", StringComparison.OrdinalIgnoreCase)).Sum(t => t.Value);
            Log($"document {i + 1}: {parts.Items.Count} parts [{string.Join(", ", partTypes)}] headings by level [{string.Join(", ", levels)}] work item types [{string.Join(", ", types.OrderByDescending(t => t.Value).Select(t => $"{t.Key}={t.Value}"))}]");
        }

        var verdict = headingParts > 0 && headingWorkItems == 0 ? "parts of type heading (as in the example answer)"
            : headingParts == 0 && headingWorkItems > 0 ? "work items of type heading (D4 work-item form)"
            : headingParts > 0 ? "both forms" : "no headings found";
        Log($"verdict: heading parts {headingParts}, work items of a heading type {headingWorkItems} → {verdict}");
        var nonGet = h.Observer.Requests.Count(q => q.Method != HttpMethod.Get);
        Log($"requests: {h.Observer.Requests.Count}, non-GET: {nonGet}");

        var text = string.Join(Environment.NewLine, report);
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        await File.WriteAllTextAsync(Path.Join(Path.GetTempPath(), "polarion-document-spike.txt"), text, ct);
        Assert.Equal(0, nonGet);
    }

    private static string Short(string text)
    {
        var oneLine = text.ReplaceLineEndings(" ");
        return oneLine.Length <= 220 ? oneLine : oneLine[..220] + " …";
    }
}
