using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PolarionMcp.Core.Infrastructure;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Core.Detection;

/// <summary>
/// Read-only probe for the acceptance test against a real instance (spec "Probe command"): calls a
/// fixed list of GET endpoints, prints what each decides and writes anonymised responses that can
/// become contract test fixtures.
/// </summary>
public sealed partial class Probe(PolarionClient client, TextWriter output)
{
    private sealed record Step(string Name, string Decides, Func<ProbeState, string?> Path);

    private sealed class ProbeState
    {
        public string? Project { get; set; }

        public List<string> WorkItems { get; } = [];

        public string? WorkItemType { get; set; }

        /// <summary>"space/document" of the first document found.</summary>
        public (string Space, string Document)? Document { get; set; }
    }

    private static readonly Step[] Steps =
    [
        new("rest-root", "version (REST root)", _ => "/"),
        new("projects", "REST API, projects, version header", _ => "/projects?page%5Bsize%5D=5"),
        new("projects-page-1000", "page size limit", _ => "/projects?page%5Bsize%5D=1000"),
        new("project", "project details", s => s.Project is null ? null : $"/projects/{E(s.Project)}"),
        new("workitems-basic", "work item list, @basic fields", s => s.Project is null ? null : $"/projects/{E(s.Project)}/workitems?page%5Bsize%5D=2&fields%5Bworkitems%5D=%40basic"),
        new("workitems-bulk", "bulk read by id query", s => s.WorkItems.Count == 0 ? null : $"/projects/{E(s.Project!)}/workitems?query={E($"id:({string.Join(' ', s.WorkItems)})")}&fields%5Bworkitems%5D=%40basic"),
        new("changed-since-range", "«changed since» with a closed range", s => s.Project is null ? null : $"/projects/{E(s.Project)}/workitems?page%5Bsize%5D=1&query={E("updated:[20000101 TO 30000101]")}"),
        new("changed-since-open", "«changed since» with an open range", s => s.Project is null ? null : $"/projects/{E(s.Project)}/workitems?page%5Bsize%5D=1&query={E("updated:[20000101 TO *]")}"),
        new("linked-workitems", "links", s => s.WorkItems.Count == 0 ? null : $"/projects/{E(s.Project!)}/workitems/{E(s.WorkItems[0])}/linkedworkitems?page%5Bsize%5D=5"),
        new("incoming-links", "incoming links query", s => s.WorkItems.Count == 0 ? null : $"/projects/{E(s.Project!)}/workitems?page%5Bsize%5D=5&fields%5Bworkitems%5D=type,linkedWorkItems&query={E($"linkedWorkItems:{s.WorkItems[0]}")}"),
        new("field-options-status", "field list, allowed values", s => s.Project is null ? null : $"/projects/{E(s.Project)}/workitems/fields/status/actions/getAvailableOptions?page%5Bsize%5D=5"),
        new("field-options-type", "work item types (requirement mapping)", s => s.Project is null ? null : PolarionPaths.FieldOptions(s.Project, "type") + "?page%5Bsize%5D=50"),
        new("field-options-linkedWorkItems", "link roles", s => s.Project is null ? null : PolarionPaths.FieldOptions(s.Project, "linkedWorkItems") + "?page%5Bsize%5D=50"),
        new("fields-metadata-project", "fields metadata, project path (Polarion 2512+)", s => s.Project is null || s.WorkItemType is null ? null : PolarionPaths.FieldsMetadata("project", s.Project, s.WorkItemType)),
        new("fields-metadata-global", "fields metadata, global path (Polarion 2512+)", s => s.Project is null || s.WorkItemType is null ? null : PolarionPaths.FieldsMetadata("global", s.Project, s.WorkItemType)),
        new("documents-project", "document list: all documents of the project", s => s.Project is null ? null : PolarionPaths.ProjectDocuments(s.Project) + "?page%5Bsize%5D=5"),
        new("documents", "document list: documents of the default space", s => s.Project is null ? null : PolarionPaths.Documents(s.Project, PolarionPaths.DefaultSpace) + "?page%5Bsize%5D=5"),
        new("document-parts", "document filter: work items of a document", s => s.Document is not { } d ? null : PolarionPaths.DocumentParts(s.Project!, d.Space, d.Document) + "?page%5Bsize%5D=5"),
        new("revisions", "history (path C, postponed)", _ => "/revisions?page%5Bsize%5D=1"),
    ];

    /// <summary>Runs all steps; returns the number of steps that answered 200.</summary>
    public async Task<int> RunAsync(string? outFolder, CancellationToken ct)
    {
        if (outFolder is not null)
        {
            Directory.CreateDirectory(outFolder);
        }

        var state = new ProbeState();
        var anonymiser = new Anonymiser();
        var ok = 0;
        foreach (var step in Steps)
        {
            var path = step.Path(state);
            if (path is null)
            {
                output.WriteLine($"SKIP {step.Name,-22} → {step.Decides} (needs a project with work items or documents)");
                continue;
            }

            RawResponse r;
            try
            {
                r = await client.GetRawAsync(path, ct).ConfigureAwait(false);
            }
            catch (PolarionException ex)
            {
                output.WriteLine($"FAIL {step.Name,-22} {ex.Message} → {step.Decides}");
                continue;
            }

            if (r.Status == HttpStatusCode.OK)
            {
                ok++;
            }

            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"GET {Template(path),-60} {(int)r.Status} {r.Elapsed.TotalSeconds:0.0} s → {step.Decides}"));
            Learn(step.Name, r, state);
            if (outFolder is not null)
            {
                var file = Path.Combine(outFolder, $"{step.Name}.json");
                File.WriteAllText(file, anonymiser.Document((int)r.Status, Template(path), HeaderSummary(r), r.Body));
            }
        }

        output.WriteLine($"{ok} of {Steps.Length} endpoints answered 200.");
        return ok;
    }

    private static void Learn(string step, RawResponse r, ProbeState state)
    {
        if (r.Status != HttpStatusCode.OK)
        {
            return;
        }

        if (step == "projects" && state.Project is null)
        {
            using var doc = JsonDocument.Parse(r.Body);
            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                state.Project = data.EnumerateArray().Select(e => CapabilityDetector.Str(e, "id")).FirstOrDefault(id => id is not null);
            }
        }

        if (step == "workitems-basic")
        {
            state.WorkItems.AddRange(CapabilityDetector.WorkItemIds(r.Body));
            state.WorkItemType = CapabilityDetector.FirstType(r.Body);
        }

        if (step == "documents" && state.Document is null)
        {
            using var doc = JsonDocument.Parse(r.Body);
            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array
                && data.EnumerateArray().Select(e => CapabilityDetector.Str(e, "id")).FirstOrDefault(id => id is not null) is { } id
                && id.Split('/') is { Length: >= 3 } parts)
            {
                state.Document = (parts[1], string.Join('/', parts[2..]));
            }
        }
    }

    /// <summary>Header names, plus values of version headers only.</summary>
    private static JsonObject HeaderSummary(RawResponse r)
    {
        var o = new JsonObject();
        if (r.Headers is null)
        {
            return o;
        }

        foreach (var h in r.Headers)
        {
            o[h.Key] = h.Key.Contains("version", StringComparison.OrdinalIgnoreCase) ? string.Join(",", h.Value) : "<present>";
        }

        return o;
    }

    /// <summary>The path with project IDs, work item IDs and ID queries replaced, for output and files.</summary>
    private static string Template(string path)
    {
        path = ProjectPath().Replace(path, "/projects/{project}");
        path = WorkItemPath().Replace(path, "/workitems/{workItem}");
        path = DocumentPath().Replace(path, "/spaces/{space}/documents/{document}");
        path = TargetType().Replace(path, "targetType={type}");
        path = LinkQuery().Replace(path, "query={link query}");
        return IdQuery().Replace(path, "query={id query}");
    }

    private static string E(string s) => Uri.EscapeDataString(s);

    [GeneratedRegex(@"/projects/[^/?]+")]
    private static partial Regex ProjectPath();

    [GeneratedRegex(@"/workitems/(?!fields)[^/?]+")]
    private static partial Regex WorkItemPath();

    [GeneratedRegex(@"/spaces/[^/?]+/documents/[^/?]+")]
    private static partial Regex DocumentPath();

    [GeneratedRegex(@"targetType=[^&]*")]
    private static partial Regex TargetType();

    [GeneratedRegex(@"query=linkedWorkItems%3A[^&]*")]
    private static partial Regex LinkQuery();

    [GeneratedRegex(@"query=id%3A[^&]*")]
    private static partial Regex IdQuery();

    /// <summary>Replaces every text value by a placeholder: no names, IDs, URLs or texts leave the company.</summary>
    internal sealed partial class Anonymiser
    {
        private readonly Dictionary<string, string> _ids = new(StringComparer.Ordinal);

        public string Document(int status, string path, JsonObject headers, string body)
        {
            JsonNode? content;
            try
            {
                content = Scrub(JsonNode.Parse(body), null);
            }
            catch (JsonException)
            {
                content = JsonValue.Create($"<non-JSON body, {body.Length} characters>");
            }

            var o = new JsonObject { ["status"] = status, ["path"] = path, ["headers"] = headers, ["body"] = content };
            return o.ToJsonString(new JsonSerializerOptions(Json.File) { WriteIndented = true });
        }

        private JsonNode? Scrub(JsonNode? node, string? key)
        {
            switch (node)
            {
                case JsonObject obj:
                    var copy = new JsonObject();
                    foreach (var (k, v) in obj)
                    {
                        copy[k] = Scrub(v, k);
                    }

                    return copy;
                case JsonArray arr:
                    return new JsonArray(arr.Select(v => Scrub(v, key)).ToArray());
                case JsonValue v when v.TryGetValue<string>(out var s):
                    return JsonValue.Create(Placeholder(key, s));
                default:
                    return node?.DeepClone();
            }
        }

        private string Placeholder(string? key, string value)
        {
            if (key is "type" or "kind" or "role" or "direction")
            {
                return SafeToken().IsMatch(value) ? value : "<text>";
            }

            if (key is "id" or "projectId")
            {
                if (!_ids.TryGetValue(value, out var mapped))
                {
                    mapped = $"ID-{_ids.Count + 1}";
                    _ids[value] = mapped;
                }

                return mapped;
            }

            if (value.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                return "<url>";
            }

            if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                return "<date>";
            }

            return "<text>";
        }

        [GeneratedRegex("^[a-z_]{1,32}$")]
        private static partial Regex SafeToken();
    }
}
