using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Core.Tools;

/// <summary>
/// The requirement types of the called project and the query terms built from them (design D4):
/// every work item query of the tools is limited to requirement types.
/// </summary>
public sealed class RequirementScope
{
    private RequirementScope(ToolInvocation inv)
    {
        Invocation = inv;
        Project = inv.Project!;
        Client = inv.Polarion;
        Types = Project.Project.RequirementTypeIds;
    }

    public ToolInvocation Invocation { get; }

    public ProjectContext Project { get; }

    public PolarionClient Client { get; }

    public string ProjectId => Project.Project.Id;

    public IReadOnlyList<string> Types { get; }

    public DetectionResult? Detection => Project.Connection.Detection;

    public bool BulkRead => Detection?.Offers(Feature.BulkRead) ?? true;

    public CancellationToken Ct => Invocation.CancellationToken;

    /// <summary>Resolves the scope; fails with the setup text when the project has no requirement types.</summary>
    public static RequirementScope Require(ToolInvocation inv)
    {
        var scope = new RequirementScope(inv);
        if (scope.Types.Count == 0)
        {
            var p = scope.Project.Project;
            var types = p.WorkItemTypes is null ? "not detected yet" : p.WorkItemTypes.Count == 0 ? "none" : string.Join(", ", p.WorkItemTypes.Select(t => t.Id));
            throw new ToolArgumentException(
                $"No requirement types set for {p.Id}. Work item types: {types}. Set them with: polarion-mcp project types {scope.Project.Connection.ShortName}/{p.Id} --set <types>");
        }

        return scope;
    }

    /// <summary>An explicit type must be a requirement type of the project (spec "Requirements only").</summary>
    public IReadOnlyList<string> CheckType(string? type)
    {
        if (string.IsNullOrWhiteSpace(type))
        {
            return Types;
        }

        var match = Types.FirstOrDefault(t => string.Equals(t, type.Trim(), StringComparison.OrdinalIgnoreCase));
        return match is null
            ? throw new ToolArgumentException($"Unknown type “{type.Trim()}” in {ProjectId}. Requirement types: {string.Join(", ", Types)}")
            : [match];
    }

    public static string TypeTerm(IEnumerable<string> types) => $"type:({string.Join(' ', types.Select(QueryValue))})";

    public static string IdTerm(IEnumerable<string> ids) => $"id:({string.Join(' ', ids.Select(QueryValue))})";

    /// <summary>A value for a Lucene term: quoted when it holds characters outside a plain token.</summary>
    public static string QueryValue(string value) =>
        value.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.')
            ? value
            : "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    public static string And(IEnumerable<string?> terms) => string.Join(" AND ", terms.Where(t => !string.IsNullOrWhiteSpace(t)));
}

/// <summary>Reads work items by ID, in bulk or one by one (design D6).</summary>
public static class WorkItemReader
{
    /// <summary>IDs per bulk query: keeps the URL short.</summary>
    public const int IdsPerQuery = 100;

    public sealed record ReadResult(Dictionary<string, JsonElement> Found, List<string> NotRequirement, List<string> NotFound)
    {
        public IEnumerable<string> Notes() =>
            NotRequirement.Select(id => $"{id}: not a requirement").Concat(NotFound.Select(id => $"{id}: not found"));
    }

    /// <summary>"PROJ/WI-1" → "WI-1"; a plain ID stays.</summary>
    public static string ShortId(string resourceId) => resourceId[(resourceId.LastIndexOf('/') + 1)..];

    /// <summary>Normalises the IDs the AI passed: trimmed, without project prefix, without duplicates.</summary>
    public static List<string> NormalizeIds(IEnumerable<string> ids) =>
        ids.Select(i => ShortId(i.Trim())).Where(i => i.Length > 0).Distinct(StringComparer.Ordinal).ToList();

    public static string FieldsParam(IEnumerable<string> fields) => "fields%5Bworkitems%5D=" + Uri.EscapeDataString(string.Join(',', fields));

    /// <summary>
    /// Reads the IDs with the given fields. With <paramref name="types"/>, only work items of these
    /// types count; the others are reported as "not a requirement". "type" is always read.
    /// </summary>
    public static async Task<ReadResult> ReadAsync(PolarionClient client, string project, IReadOnlyList<string> ids, IReadOnlyList<string>? types,
        IEnumerable<string> fields, bool bulk, CancellationToken ct)
    {
        var fieldList = fields.ToList();
        if (!fieldList.Contains("@all") && !fieldList.Contains("type"))
        {
            fieldList.Add("type");
        }

        var found = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var notRequirement = new List<string>();
        var notFound = new List<string>();
        if (bulk)
        {
            foreach (var chunk in ids.Chunk(IdsPerQuery))
            {
                var query = RequirementScope.And([RequirementScope.IdTerm(chunk), types is null ? null : RequirementScope.TypeTerm(types)]);
                var page = await client.GetAllAsync($"{PolarionPaths.WorkItems(project)}?query={Uri.EscapeDataString(query)}&{FieldsParam(fieldList)}", chunk.Length, ct).ConfigureAwait(false);
                foreach (var item in page.Items)
                {
                    if (CapabilityDetector.Str(item, "id") is { } rid)
                    {
                        found[ShortId(rid)] = item;
                    }
                }
            }

            var missing = ids.Where(id => !found.ContainsKey(id)).ToList();
            if (types is not null && missing.Count > 0)
            {
                // Tell "not a requirement" from "not found" (spec "Requirements only").
                var other = new HashSet<string>(StringComparer.Ordinal);
                foreach (var chunk in missing.Chunk(IdsPerQuery))
                {
                    var page = await client.GetAllAsync($"{PolarionPaths.WorkItems(project)}?query={Uri.EscapeDataString(RequirementScope.IdTerm(chunk))}&{FieldsParam(["type"])}", chunk.Length, ct).ConfigureAwait(false);
                    other.UnionWith(page.Items.Select(i => CapabilityDetector.Str(i, "id")).OfType<string>().Select(ShortId));
                }

                notRequirement.AddRange(missing.Where(other.Contains));
                notFound.AddRange(missing.Where(id => !other.Contains(id)));
            }
            else
            {
                notFound.AddRange(missing);
            }

            return new ReadResult(found, notRequirement, notFound);
        }

        // Without "bulk read": one by one, at most 4 in parallel (the client limits per connection too).
        var results = new System.Collections.Concurrent.ConcurrentDictionary<string, JsonElement?>(StringComparer.Ordinal);
        await Parallel.ForEachAsync(ids, new ParallelOptions { MaxDegreeOfParallelism = PolarionClient.MaxParallel, CancellationToken = ct }, async (id, token) =>
        {
            var r = await client.GetRawAsync($"{PolarionPaths.WorkItem(project, id)}?{FieldsParam(fieldList)}", token).ConfigureAwait(false);
            if (r.Status == HttpStatusCode.NotFound)
            {
                results[id] = null;
                return;
            }

            if (r.Status != HttpStatusCode.OK)
            {
                throw client.Map(r.Status, r.Body);
            }

            using var doc = JsonDocument.Parse(r.Body);
            results[id] = doc.RootElement.TryGetProperty("data", out var data) ? data.Clone() : null;
        }).ConfigureAwait(false);

        foreach (var id in ids)
        {
            if (results.GetValueOrDefault(id) is not { } item)
            {
                notFound.Add(id);
            }
            else if (types is not null && !types.Contains(CapabilityDetector.Attr(item, "type") ?? "", StringComparer.Ordinal))
            {
                notRequirement.Add(id);
            }
            else
            {
                found[id] = item;
            }
        }

        return new ReadResult(found, notRequirement, notFound);
    }

    /// <summary>
    /// The value of an attribute or relationship as tool output: rich text as plain text, references
    /// as IDs, other values as they are. Null for empty values.
    /// </summary>
    public static JsonNode? FieldValue(JsonElement item, string field)
    {
        if (item.TryGetProperty("attributes", out var attrs) && attrs.ValueKind == JsonValueKind.Object && attrs.TryGetProperty(field, out var v))
        {
            return Convert(v);
        }

        if (item.TryGetProperty("relationships", out var rels) && rels.ValueKind == JsonValueKind.Object && rels.TryGetProperty(field, out var r)
            && r.ValueKind == JsonValueKind.Object && r.TryGetProperty("data", out var data))
        {
            return data.ValueKind switch
            {
                JsonValueKind.Object => CapabilityDetector.Str(data, "id") is { } id ? JsonValue.Create(ShortId(id)) : null,
                JsonValueKind.Array => new JsonArray(data.EnumerateArray().Select(d => CapabilityDetector.Str(d, "id")).OfType<string>()
                    .Select(id => (JsonNode?)JsonValue.Create(ShortId(id))).ToArray()),
                _ => null,
            };
        }

        return null;
    }

    /// <summary>All attribute and relationship names of an item (for "all").</summary>
    public static IEnumerable<string> FieldNames(JsonElement item)
    {
        foreach (var section in new[] { "attributes", "relationships" })
        {
            if (item.TryGetProperty(section, out var o) && o.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in o.EnumerateObject())
                {
                    yield return p.Name;
                }
            }
        }
    }

    public static JsonNode? Convert(JsonElement v)
    {
        switch (v.ValueKind)
        {
            case JsonValueKind.Null or JsonValueKind.Undefined:
                return null;
            case JsonValueKind.String:
                return v.GetString() is { Length: > 0 } s ? JsonValue.Create(s) : null;
            case JsonValueKind.Object when v.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.String
                                           && v.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String:
                var text = string.Equals(type.GetString(), "text/html", StringComparison.OrdinalIgnoreCase) ? HtmlText.ToText(value.GetString()) : value.GetString();
                return string.IsNullOrEmpty(text) ? null : JsonValue.Create(text);
            case JsonValueKind.Array:
                var arr = new JsonArray(v.EnumerateArray().Select(Convert).Where(n => n is not null).ToArray());
                return arr.Count == 0 ? null : arr;
            default:
                return JsonNode.Parse(v.GetRawText());
        }
    }

    /// <summary>Sorts work item IDs naturally: prefix, then number ("XPR-2" before "XPR-10").</summary>
    public static int CompareIds(string? a, string? b)
    {
        static (string Prefix, long Number) Split(string s)
        {
            var i = s.Length;
            while (i > 0 && char.IsDigit(s[i - 1]))
            {
                i--;
            }

            return (s[..i], i < s.Length && s.Length - i <= 18 ? long.Parse(s[i..], CultureInfo.InvariantCulture) : -1);
        }

        var (pa, na) = Split(a ?? "");
        var (pb, nb) = Split(b ?? "");
        var c = string.CompareOrdinal(pa, pb);
        return c != 0 ? c : na != nb ? na.CompareTo(nb) : string.CompareOrdinal(a, b);
    }

    /// <summary>"Not supported by X: …" when the connection found the feature missing.</summary>
    public static void RequireFeature(ProjectContext project, Feature feature)
    {
        if (project.Connection.Detection is { } d && !d.Offers(feature))
        {
            throw new ToolArgumentException($"Not supported by {project.Connection.ShortName}: {feature.Display()}");
        }
    }
}
