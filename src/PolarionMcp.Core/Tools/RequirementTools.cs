using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Core.Tools;

/// <summary>Builds Polarion query terms (design D5).</summary>
public static partial class Query
{
    /// <summary>A value as query token; quoted when it holds more than word characters.</summary>
    public static string Value(string v) => PlainToken().IsMatch(v) ? v : "\"" + v.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    public static string Terms(string field, IEnumerable<string> values) => $"{field}:({string.Join(' ', values.Select(Value))})";

    public static string And(IEnumerable<string?> terms) => string.Join(" AND ", terms.Where(t => !string.IsNullOrWhiteSpace(t)));

    [GeneratedRegex(@"^[\w.\-]+$")]
    private static partial Regex PlainToken();
}

/// <summary>Handlers of the phase 1 read tools (spec requirement-tools).</summary>
internal static class RequirementTools
{
    public const int MaxIds = 200;
    private const int IdPageMax = 1000;
    private const int DocumentMax = 10_000;
    private const int Chunk = 100;
    private static readonly string[] DefaultFields = ["title", "type", "status", "updated"];

    // ------------------------------------------------------------ shared checks

    /// <summary>The project's requirement types, or the setup text of spec "Requirements only".</summary>
    internal static IReadOnlyList<string> RequirementTypes(ProjectContext project)
    {
        if (project.Project.RequirementTypes is { Count: > 0 } types)
        {
            return types;
        }

        var all = project.Project.WorkItemTypes is { Count: > 0 } wt ? string.Join(", ", wt.Select(t => t.Id)) : "not detected yet";
        throw new ToolArgumentException(
            $"No requirement types set for {project.Project.Id}. Work item types: {all}. " +
            $"Set them with: polarion-mcp project types {project.Connection.ShortName}/{project.Project.Id} --set <types>");
    }

    /// <summary>The requirement types to query: all of the project, or the one given as <c>type</c>.</summary>
    private static IReadOnlyList<string> TypesFor(ToolInvocation inv, out string? chosen)
    {
        var types = RequirementTypes(inv.Project!);
        var asked = inv.Args.String("type");
        chosen = null;
        if (asked is null)
        {
            return types;
        }

        var match = types.FirstOrDefault(t => string.Equals(t, asked, StringComparison.OrdinalIgnoreCase))
            ?? throw new ToolArgumentException($"Unknown type “{asked}” in {inv.Project!.Project.Id}. Requirement types: {string.Join(", ", types)}");
        chosen = match;
        return [match];
    }

    private static string P(ToolInvocation inv) => Uri.EscapeDataString(inv.Project!.Project.Id);

    private static string Q(string query) => Uri.EscapeDataString(query);

    private static bool Offers(ToolInvocation inv, Feature f) => inv.Project!.Connection.Detection?.Offers(f) ?? true;

    /// <summary>"XPR_FW/XPR-12" → "XPR-12".</summary>
    internal static string LocalId(string? resourceId) => resourceId is null ? "" : resourceId[(resourceId.LastIndexOf('/') + 1)..];

    // ------------------------------------------------------------ polarion_list_documents

    public static async Task<ToolOutput> ListDocumentsAsync(ToolInvocation inv)
    {
        var client = inv.Polarion;
        var ct = inv.CancellationToken;
        var spaces = await client.GetAllAsync($"/projects/{P(inv)}/spaces", 1000, ct).ConfigureAwait(false);
        var docs = new List<(string Space, string Id, string? Title)>();
        foreach (var space in spaces.Items.Select(s => LocalId(CapabilityDetector.Str(s, "id"))).Where(s => s.Length > 0))
        {
            var list = await client.GetAllAsync($"/projects/{P(inv)}/spaces/{Uri.EscapeDataString(space)}/documents", 1000, ct).ConfigureAwait(false);
            docs.AddRange(list.Items.Select(d => (space, LocalId(CapabilityDetector.Str(d, "id")), CapabilityDetector.Attr(d, "title"))));
        }

        docs = [.. docs.OrderBy(d => d.Space, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.Id, StringComparer.OrdinalIgnoreCase)];
        var key = $"documents|{inv.Project!.Connection.ShortName}/{inv.Project.Project.Id}";
        var start = Cursor.Read(inv.Args.String("cursor"), key) - 1;
        var rb = new ResponseBuilder(inv.Settings.ResponseBudgetChars);
        var i = start;
        for (; i < docs.Count; i++)
        {
            var d = docs[i];
            if (!rb.TryAdd(new JsonObject { ["space"] = d.Space, ["id"] = d.Id, ["title"] = d.Title }, d.Id))
            {
                break;
            }
        }

        var more = i < docs.Count;
        var text = rb.Build($"{docs.Count} documents in {inv.Project.Project.Id}" + (more ? $", showing {rb.Count} from {start + 1}" : ""),
            docs.Count, more, more ? Cursor.Create(key, i + 1) : null);
        return new ToolOutput(text, rb.Count);
    }

    // ------------------------------------------------------------ polarion_list_fields

    public static async Task<ToolOutput> ListFieldsAsync(ToolInvocation inv)
    {
        var types = TypesFor(inv, out var chosen);
        var type = chosen ?? types[0];
        var fields = await FieldCatalog.LoadAsync(inv.Polarion, inv.Project!, type, withOptions: true, inv.CancellationToken).ConfigureAwait(false);
        var rb = new ResponseBuilder(inv.Settings.ResponseBudgetChars);
        var included = 0;
        foreach (var f in fields.Fields)
        {
            var item = new JsonObject
            {
                ["id"] = f.Id,
                ["name"] = f.Name,
                ["dataType"] = f.DataType,
                ["custom"] = f.Custom,
                ["required"] = f.Required,
            };
            if (f.AllowedValues is { Count: > 0 } values)
            {
                item["allowedValues"] = new JsonArray(values.Select(v => (JsonNode?)new JsonObject { ["id"] = v.Id, ["name"] = v.Name }).ToArray());
            }

            if (!rb.TryAdd(item, f.Id))
            {
                rb.Note($"{fields.Fields.Count - included} fields left out (response budget)");
                break;
            }

            included++;
        }

        var p = inv.Project!.Project;
        var extra = new JsonObject
        {
            ["project"] = p.Id,
            ["type"] = type,
            ["source"] = fields.Source,
            ["requirementTypes"] = new JsonArray(RequirementTypes(inv.Project).Select(t => (JsonNode?)new JsonObject
            {
                ["id"] = t,
                ["name"] = p.WorkItemTypes?.FirstOrDefault(w => w.Id == t)?.Name ?? t,
            }).ToArray()),
            ["linkRoles"] = new JsonArray((p.LinkRoles ?? []).Select(r => (JsonNode?)new JsonObject { ["id"] = r.Id, ["name"] = r.Name }).ToArray()),
        };
        var text = rb.Build($"{fields.Fields.Count} fields of type {type} in {p.Id} (source: {fields.Source})", fields.Fields.Count, included < fields.Fields.Count, extra: extra);
        return new ToolOutput(text, included);
    }

    // ------------------------------------------------------------ polarion_list_requirement_ids

    public static async Task<ToolOutput> ListRequirementIdsAsync(ToolInvocation inv)
    {
        var types = TypesFor(inv, out _);
        var args = inv.Args;
        var terms = new List<string> { Query.Terms("type", types) };
        if (args.StringList("status") is { Count: > 0 } status)
        {
            terms.Add(Query.Terms("status", status));
        }

        if (args.String("query") is { Length: > 0 } userQuery)
        {
            terms.Add($"({userQuery})");
        }

        if (args.String("changedSince") is { Length: > 0 } since)
        {
            if (!Offers(inv, Feature.ChangedSince))
            {
                throw new ToolArgumentException($"Not supported by {inv.Project!.Connection.ShortName}: {Feature.ChangedSince.Display()}");
            }

            if (!DateOnly.TryParseExact(since, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                throw new ToolArgumentException("Parameter “changedSince” must be a date like 2026-10-01.");
            }

            // The closed range is what the detection proved (design D5).
            terms.Add($"updated:[{date:yyyyMMdd} TO 30000101]");
        }

        var query = Query.And(terms);
        var document = args.String("document");
        var key = $"ids|{inv.Project!.Connection.ShortName}/{inv.Project.Project.Id}|{document}|{query}";
        var page = Cursor.Read(args.String("cursor"), key);
        var size = Math.Max(1, Math.Min(inv.Polarion.PageSizeLimit, IdPageMax));

        IReadOnlyList<string> ids;
        int total;
        if (document is null)
        {
            var result = await inv.Polarion.GetPageAsync($"/projects/{P(inv)}/workitems?query={Q(query)}&fields%5Bworkitems%5D=id", page, size, inv.CancellationToken).ConfigureAwait(false);
            ids = result.Items.Select(e => LocalId(CapabilityDetector.Str(e, "id"))).ToList();
            total = result.TotalCount ?? ids.Count;
        }
        else
        {
            var all = await DocumentIdsAsync(inv, document, query).ConfigureAwait(false);
            total = all.Count;
            ids = all.Skip((page - 1) * size).Take(size).ToList();
        }

        var rb = new ResponseBuilder(inv.Settings.ResponseBudgetChars);
        var shown = 0;
        foreach (var id in ids)
        {
            if (!rb.TryAdd(JsonValue.Create(id)))
            {
                break;
            }

            shown++;
        }

        // An ID page never exceeds the budget in practice (about 15 characters per ID); if it does,
        // the next page starts after the IDs shown.
        var consumed = ((page - 1) * size) + shown;
        var more = consumed < total;
        string? next = null;
        if (more)
        {
            if (shown == ids.Count)
            {
                next = Cursor.Create(key, page + 1);
            }
            else
            {
                rb.Note($"page cut to {shown} IDs by the response budget; the next cursor repeats this page");
                next = Cursor.Create(key, page);
            }
        }

        var from = total == 0 ? 0 : ((page - 1) * size) + 1;
        var summary = total == 0
            ? $"No requirements found in {inv.Project.Project.Id}"
            : $"{total} requirements in {inv.Project.Project.Id}, IDs {from}–{from + shown - 1}";
        return new ToolOutput(rb.Build(summary, total, more, next), shown);
    }

    /// <summary>IDs of the document's work items that match the query, in document order (design D5).</summary>
    private static async Task<List<string>> DocumentIdsAsync(ToolInvocation inv, string document, string query)
    {
        if (!Offers(inv, Feature.DocumentList))
        {
            throw new ToolArgumentException($"Not supported by {inv.Project!.Connection.ShortName}: {Feature.DocumentList.Display()}");
        }

        if (!Offers(inv, Feature.BulkRead))
        {
            throw new ToolArgumentException($"Not supported by {inv.Project!.Connection.ShortName}: {Feature.BulkRead.Display()} (needed for the document filter)");
        }

        var slash = document.IndexOf('/');
        var space = slash > 0 ? document[..slash] : "_default";
        var name = slash > 0 ? document[(slash + 1)..] : document;
        PolarionPage parts;
        try
        {
            parts = await inv.Polarion.GetAllAsync(
                $"/projects/{P(inv)}/spaces/{Uri.EscapeDataString(space)}/documents/{Uri.EscapeDataString(name)}/parts", DocumentMax, inv.CancellationToken).ConfigureAwait(false);
        }
        catch (PolarionException ex) when (ex.Status == HttpStatusCode.NotFound)
        {
            throw new ToolArgumentException($"Unknown document “{document}” in {inv.Project!.Project.Id}. Use polarion_list_documents.");
        }

        var inDocument = parts.Items
            .Select(e => e.TryGetProperty("relationships", out var r) && r.TryGetProperty("workItem", out var w) && w.TryGetProperty("data", out var d)
                ? LocalId(CapabilityDetector.Str(d, "id"))
                : "")
            .Where(id => id.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var matching = new HashSet<string>(StringComparer.Ordinal);
        foreach (var chunk in inDocument.Chunk(Chunk))
        {
            var q = Query.And([Query.Terms("id", chunk), query]);
            var found = await inv.Polarion.GetAllAsync($"/projects/{P(inv)}/workitems?query={Q(q)}&fields%5Bworkitems%5D=id", Chunk, inv.CancellationToken).ConfigureAwait(false);
            matching.UnionWith(found.Items.Select(e => LocalId(CapabilityDetector.Str(e, "id"))));
        }

        return inDocument.Where(matching.Contains).ToList();
    }

    // ------------------------------------------------------------ polarion_get_requirements

    public static async Task<ToolOutput> GetRequirementsAsync(ToolInvocation inv)
    {
        var ids = Ids(inv);
        var types = RequirementTypes(inv.Project!);
        var asked = inv.Args.StringList("fields");
        string fieldParam;
        IReadOnlyList<string>? chosen;
        if (asked is null || asked.Count == 0)
        {
            chosen = DefaultFields;
            fieldParam = string.Join(',', DefaultFields);
        }
        else if (asked.Any(f => string.Equals(f, "all", StringComparison.OrdinalIgnoreCase)))
        {
            chosen = null;
            fieldParam = "@all";
        }
        else
        {
            var known = await FieldCatalog.LoadAsync(inv.Polarion, inv.Project!, types[0], withOptions: false, inv.CancellationToken).ConfigureAwait(false);
            var valid = known.Fields.Select(f => f.Id).Append("id").ToList();
            if (asked.FirstOrDefault(f => !valid.Contains(f, StringComparer.Ordinal)) is { } unknown)
            {
                throw new ToolArgumentException($"Unknown field “{unknown}”. Fields: {string.Join(", ", valid.Where(v => v != "id"))}");
            }

            chosen = asked.Where(f => f != "id").ToList();
            fieldParam = string.Join(',', chosen.Append("type").Distinct(StringComparer.Ordinal));
        }

        var found = await ReadAsync(inv, ids, types, fieldParam).ConfigureAwait(false);
        var rb = new ResponseBuilder(inv.Settings.ResponseBudgetChars, ids.Sum(i => i.Length + 3));
        await AddMissingNotesAsync(inv, ids, found, rb).ConfigureAwait(false);

        var remaining = new List<string>();
        foreach (var id in ids.Where(found.ContainsKey))
        {
            if (remaining.Count > 0 || !rb.TryAdd(ItemFor(id, found[id], chosen), id))
            {
                remaining.Add(id);
            }
        }

        var shown = found.Count - remaining.Count;
        var summary = $"{shown} requirements read in {inv.Project!.Project.Id}" + (remaining.Count > 0 ? $"; {remaining.Count} more in remainingIds" : "");
        return new ToolOutput(rb.Build(summary, found.Count, remaining.Count > 0, remainingIds: remaining), shown);
    }

    private static List<string> Ids(ToolInvocation inv)
    {
        var ids = inv.Args.StringList("ids") ?? throw new ToolArgumentException("Parameter “ids” is missing.");
        if (ids.Count == 0)
        {
            throw new ToolArgumentException("Parameter “ids” is missing.");
        }

        return ids.Count > MaxIds ? throw new ToolArgumentException($"At most {MaxIds} IDs per call") : [.. ids];
    }

    /// <summary>Reads the requirements among <paramref name="ids"/>: in bulk, or one by one (design D6).</summary>
    private static async Task<Dictionary<string, JsonElement>> ReadAsync(ToolInvocation inv, IReadOnlyList<string> ids, IReadOnlyList<string> types, string fields)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var f = Uri.EscapeDataString(fields);
        if (Offers(inv, Feature.BulkRead))
        {
            foreach (var chunk in ids.Chunk(Math.Min(Chunk, inv.Polarion.PageSizeLimit)))
            {
                var q = Query.And([Query.Terms("id", chunk), Query.Terms("type", types)]);
                var page = await inv.Polarion.GetAllAsync($"/projects/{P(inv)}/workitems?query={Q(q)}&fields%5Bworkitems%5D={f}", chunk.Length, inv.CancellationToken).ConfigureAwait(false);
                foreach (var e in page.Items)
                {
                    result[LocalId(CapabilityDetector.Str(e, "id"))] = e;
                }
            }

            return result;
        }

        // Without bulk read: one GET per ID; the client keeps at most 4 open (spec "Load limits").
        var reads = ids.Select(async id =>
        {
            try
            {
                using var doc = await inv.Polarion.GetAsync($"/projects/{P(inv)}/workitems/{Uri.EscapeDataString(id)}?fields%5Bworkitems%5D={f}", inv.CancellationToken).ConfigureAwait(false);
                return (id, item: (JsonElement?)doc.RootElement.GetProperty("data").Clone());
            }
            catch (PolarionException ex) when (ex.Status == HttpStatusCode.NotFound)
            {
                return (id, item: null);
            }
        });
        foreach (var (id, item) in await Task.WhenAll(reads).ConfigureAwait(false))
        {
            if (item is { } e && CapabilityDetector.Attr(e, "type") is { } t && types.Contains(t, StringComparer.Ordinal))
            {
                result[id] = e;
            }
        }

        return result;
    }

    /// <summary>Notes for IDs that were not returned: "not a requirement" or "not found".</summary>
    private static async Task AddMissingNotesAsync(ToolInvocation inv, IReadOnlyList<string> ids, IReadOnlyDictionary<string, JsonElement> found, ResponseBuilder rb)
    {
        var missing = ids.Where(id => !found.ContainsKey(id)).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        var existing = new HashSet<string>(StringComparer.Ordinal);
        if (Offers(inv, Feature.BulkRead))
        {
            foreach (var chunk in missing.Chunk(Chunk))
            {
                var page = await inv.Polarion.GetAllAsync($"/projects/{P(inv)}/workitems?query={Q(Query.Terms("id", chunk))}&fields%5Bworkitems%5D=type", chunk.Length, inv.CancellationToken).ConfigureAwait(false);
                existing.UnionWith(page.Items.Select(e => LocalId(CapabilityDetector.Str(e, "id"))));
            }
        }

        foreach (var id in missing)
        {
            rb.Note(existing.Contains(id) ? $"{id}: not a requirement" : $"{id}: not found");
        }
    }

    private static JsonObject ItemFor(string id, JsonElement e, IReadOnlyList<string>? chosen)
    {
        var item = new JsonObject { ["id"] = id };
        if (!e.TryGetProperty("attributes", out var attrs) || attrs.ValueKind != JsonValueKind.Object)
        {
            return item;
        }

        foreach (var prop in attrs.EnumerateObject())
        {
            if (chosen is not null && !chosen.Contains(prop.Name, StringComparer.Ordinal))
            {
                continue;
            }

            item[prop.Name] = Value(prop.Value);
        }

        return item;
    }

    /// <summary>Field value for the answer: rich text as plain text, everything else as is.</summary>
    private static JsonNode? Value(JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.Object && CapabilityDetector.Str(v, "type") is { } t && t.StartsWith("text/", StringComparison.Ordinal))
        {
            var text = CapabilityDetector.Str(v, "value") ?? "";
            return t == "text/html" ? HtmlText.ToText(text) : text;
        }

        return JsonNode.Parse(v.GetRawText());
    }

    // ------------------------------------------------------------ polarion_get_links

    private sealed record Link(string Of, string Role, string Direction, string Project, string Id);

    public static async Task<ToolOutput> GetLinksAsync(ToolInvocation inv)
    {
        var ids = Ids(inv);
        var types = RequirementTypes(inv.Project!);
        var project = inv.Project!.Project;
        var direction = (inv.Args.String("direction") ?? "both").ToLowerInvariant();
        if (direction is not ("out" or "in" or "both"))
        {
            throw new ToolArgumentException("Parameter “direction” must be out, in or both.");
        }

        var roles = inv.Args.StringList("roles");
        if (roles is { Count: > 0 } && project.LinkRoles is { Count: > 0 } knownRoles
            && roles.FirstOrDefault(r => knownRoles.All(k => k.Id != r)) is { } unknownRole)
        {
            throw new ToolArgumentException($"Unknown link role “{unknownRole}” in {project.Id}. Link roles: {string.Join(", ", knownRoles.Select(k => k.Id))}");
        }

        var rb = new ResponseBuilder(inv.Settings.ResponseBudgetChars, ids.Sum(i => i.Length + 3));
        var requirements = await ReadAsync(inv, ids, types, "type,linkedWorkItems").ConfigureAwait(false);
        await AddMissingNotesAsync(inv, ids, requirements, rb).ConfigureAwait(false);

        var links = new List<Link>();
        if (direction is "out" or "both")
        {
            links.AddRange(await OutgoingAsync(inv, requirements).ConfigureAwait(false));
        }

        if (direction is "in" or "both")
        {
            links.AddRange(await IncomingAsync(inv, requirements.Keys.ToList(), rb).ConfigureAwait(false));
        }

        if (roles is { Count: > 0 })
        {
            links = links.Where(l => roles.Contains(l.Role, StringComparer.Ordinal)).ToList();
        }

        var details = await TargetDetailsAsync(inv, links, rb).ConfigureAwait(false);
        var remaining = new List<string>();
        var shownLinks = 0;
        foreach (var id in ids.Where(requirements.ContainsKey))
        {
            var list = new JsonArray();
            foreach (var l in links.Where(l => l.Of == id && details.ContainsKey((l.Project, l.Id))))
            {
                var (type, title) = details[(l.Project, l.Id)];
                list.Add(new JsonObject
                {
                    ["role"] = l.Role,
                    ["direction"] = l.Direction,
                    ["id"] = l.Id,
                    ["project"] = string.Equals(l.Project, project.Id, StringComparison.OrdinalIgnoreCase) ? null : l.Project,
                    ["type"] = type,
                    ["title"] = title,
                });
            }

            var count = list.Count;
            var item = new JsonObject { ["id"] = id, ["links"] = list };
            if (remaining.Count > 0 || !rb.TryAdd(item, id))
            {
                remaining.Add(id);
                continue;
            }

            if (count == 0)
            {
                // RemoveEmpty dropped the empty list; say so explicitly.
                ((JsonObject)item)["links"] = new JsonArray();
            }

            shownLinks += count;
        }

        var shown = requirements.Count - remaining.Count;
        var summary = $"{shownLinks} links for {shown} requirements in {project.Id}" + (remaining.Count > 0 ? $"; {remaining.Count} more in remainingIds" : "");
        return new ToolOutput(rb.Build(summary, requirements.Count, remaining.Count > 0, remainingIds: remaining), shown);
    }

    /// <summary>Outgoing links from the linkedWorkItems relationship, or per item (design D7).</summary>
    private static async Task<List<Link>> OutgoingAsync(ToolInvocation inv, IReadOnlyDictionary<string, JsonElement> requirements)
    {
        var links = new List<Link>();
        var withoutRelationship = new List<string>();
        foreach (var (id, e) in requirements)
        {
            if (e.TryGetProperty("relationships", out var r) && r.TryGetProperty("linkedWorkItems", out var lw) && lw.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                links.AddRange(data.EnumerateArray().Select(d => ParseLink(id, CapabilityDetector.Str(d, "id"), null)).OfType<Link>());
            }
            else
            {
                withoutRelationship.Add(id);
            }
        }

        var perItem = withoutRelationship.Select(async id =>
        {
            var page = await inv.Polarion.GetAllAsync($"/projects/{P(inv)}/workitems/{Uri.EscapeDataString(id)}/linkedworkitems", 1000, inv.CancellationToken).ConfigureAwait(false);
            return page.Items.Select(d => ParseLink(id, CapabilityDetector.Str(d, "id"), CapabilityDetector.Attr(d, "role"))).OfType<Link>().ToList();
        });
        foreach (var list in await Task.WhenAll(perItem).ConfigureAwait(false))
        {
            links.AddRange(list);
        }

        return links;
    }

    /// <summary>"PROJ/WI/role/TPROJ/TWI" → link from WI to TWI.</summary>
    private static Link? ParseLink(string of, string? resourceId, string? role)
    {
        var parts = resourceId?.Split('/') ?? [];
        return parts.Length >= 5 ? new Link(of, role ?? parts[2], "out", parts[3], parts[4]) : null;
    }

    /// <summary>Incoming links: work items of the project that link to the requirements (design D7).</summary>
    private static async Task<List<Link>> IncomingAsync(ToolInvocation inv, IReadOnlyList<string> ids, ResponseBuilder rb)
    {
        var project = inv.Project!.Project.Id;
        var links = new List<Link>();
        if (ids.Count == 0)
        {
            return links;
        }

        var sources = new List<JsonElement>();
        try
        {
            foreach (var chunk in ids.Chunk(Chunk))
            {
                var page = await inv.Polarion.GetAllAsync(
                    $"/projects/{P(inv)}/workitems?query={Q(Query.Terms("linkedWorkItems", chunk))}&fields%5Bworkitems%5D=type,linkedWorkItems", 1000, inv.CancellationToken).ConfigureAwait(false);
                sources.AddRange(page.Items);
            }
        }
        catch (PolarionException ex) when (ex.Status is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
        {
            rb.Note("incoming links not supported by this instance");
            return links;
        }

        var wanted = ids.ToHashSet(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            var sourceId = LocalId(CapabilityDetector.Str(source, "id"));
            if (!source.TryGetProperty("relationships", out var r) || !r.TryGetProperty("linkedWorkItems", out var lw) || !lw.TryGetProperty("data", out var data))
            {
                continue;
            }

            foreach (var d in data.EnumerateArray())
            {
                var parts = (CapabilityDetector.Str(d, "id") ?? "").Split('/');
                if (parts.Length >= 5 && string.Equals(parts[3], project, StringComparison.OrdinalIgnoreCase) && wanted.Contains(parts[4]))
                {
                    links.Add(new Link(parts[4], parts[2], "in", project, sourceId));
                }
            }
        }

        return links;
    }

    /// <summary>
    /// Type and title of each link target. Targets in projects the AI may not see are left out and
    /// counted per project in the notes (spec "Links").
    /// </summary>
    private static async Task<Dictionary<(string Project, string Id), (string? Type, string? Title)>> TargetDetailsAsync(ToolInvocation inv, IReadOnlyList<Link> links, ResponseBuilder rb)
    {
        var details = new Dictionary<(string, string), (string?, string?)>();
        foreach (var group in links.GroupBy(l => l.Project, StringComparer.OrdinalIgnoreCase))
        {
            var targetProject = inv.Project!.Connection.FindProject(group.Key);
            var count = group.Count();
            if (targetProject is not { IsOffered: true })
            {
                rb.Note($"{group.Key}: no read access – {count} links left out");
                continue;
            }

            var targets = group.Select(l => l.Id).Distinct(StringComparer.Ordinal).ToList();
            var found = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            try
            {
                foreach (var chunk in targets.Chunk(Chunk))
                {
                    var page = await inv.Polarion.GetAllAsync(
                        $"/projects/{Uri.EscapeDataString(targetProject.Id)}/workitems?query={Q(Query.Terms("id", chunk))}&fields%5Bworkitems%5D=type,title", chunk.Length, inv.CancellationToken).ConfigureAwait(false);
                    foreach (var e in page.Items)
                    {
                        found[LocalId(CapabilityDetector.Str(e, "id"))] = e;
                    }
                }
            }
            catch (PolarionException ex) when (ex.Status == HttpStatusCode.Forbidden)
            {
                rb.Note($"{group.Key}: no read access – {count} links left out");
                continue;
            }

            foreach (var id in targets)
            {
                if (found.TryGetValue(id, out var e))
                {
                    details[(group.Key, id)] = (CapabilityDetector.Attr(e, "type"), CapabilityDetector.Attr(e, "title"));
                }
                else
                {
                    rb.Note($"{id}: linked work item not found (deleted?)");
                }
            }
        }

        return details;
    }
}
