using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Core.Tools;

/// <summary>The phase 1 read tools (spec requirement-tools). GET only, stateless.</summary>
public static partial class RequirementTools
{
    public const int MaxIds = 200;
    public const int MaxIdPage = 1000;
    public const int MaxDocumentParts = 10_000;
    public const int MaxIncoming = 5000;
    public static readonly string[] DefaultFields = ["title", "type", "status", "updated"];

    // ---------------------------------------------------------------- polarion_list_documents

    public static async Task<ToolOutput> ListDocumentsAsync(ToolInvocation inv)
    {
        var project = inv.Project!;
        WorkItemReader.RequireFeature(project, Feature.DocumentList);
        var client = inv.Polarion;
        var ct = inv.CancellationToken;
        var p = project.Project.Id;

        var documents = new List<(string Space, string Id, string? Title)>();
        var listed = false;
        if (project.Connection.Detection?.DocumentListScope != "default-space")
        {
            try
            {
                var page = await client.GetAllAsync(PolarionPaths.ProjectDocuments(p) + "?" + "fields%5Bdocuments%5D=title", 10_000, ct).ConfigureAwait(false);
                foreach (var d in page.Items)
                {
                    if (SpaceAndDocument(CapabilityDetector.Str(d, "id") ?? "") is var (space, id))
                    {
                        documents.Add((space, id, CapabilityDetector.Attr(d, "title")));
                    }
                }

                listed = true;
            }
            catch (PolarionException ex) when (ex.Status is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
            {
            }
        }

        if (!listed)
        {
            var page = await client.GetAllAsync(PolarionPaths.Documents(p, PolarionPaths.DefaultSpace) + "?" + "fields%5Bdocuments%5D=title", 10_000, ct).ConfigureAwait(false);
            documents.AddRange(page.Items.Select(d => (PolarionPaths.DefaultSpace, Id: DocumentId(CapabilityDetector.Str(d, "id") ?? ""), CapabilityDetector.Attr(d, "title")))
                .Where(d => d.Id.Length > 0));
        }

        documents = [.. documents.OrderBy(d => d.Space, StringComparer.Ordinal).ThenBy(d => d.Id, StringComparer.Ordinal)];
        var hash = Cursor.Hash("documents", project.Connection.ShortName, p);
        var cursor = Cursor.Decode(inv.Args.String("cursor"), hash);
        var builder = new ResponseBuilder(inv.ResponseBudget, "documents");
        var start = cursor.Page - 1;
        var next = start;
        for (; next < documents.Count; next++)
        {
            var d = documents[next];
            if (!builder.TryAdd(new JsonObject { ["space"] = d.Space, ["id"] = d.Id, ["title"] = d.Title }, d.Id))
            {
                break;
            }
        }

        var more = next < documents.Count;
        var summary = documents.Count == 0 ? $"No documents in {p}." : $"{builder.Count} of {documents.Count} document(s) in {p}.";
        return new ToolOutput(builder.Build(summary, documents.Count, more, more ? new Cursor(next + 1).Encode(hash) : null), builder.Count);
    }

    /// <summary>Space and document ID from "PROJ/space/doc"; null for any other shape.</summary>
    private static (string Space, string Id)? SpaceAndDocument(string resourceId)
    {
        var parts = resourceId.Split('/');
        return parts.Length >= 3 ? (parts[1], string.Join('/', parts[2..])) : null;
    }

    /// <summary>Document ID from "PROJ/space/doc".</summary>
    private static string DocumentId(string resourceId)
    {
        var parts = resourceId.Split('/');
        return parts.Length >= 3 ? string.Join('/', parts[2..]) : parts[^1];
    }

    // ---------------------------------------------------------------- polarion_list_fields

    public static async Task<ToolOutput> ListFieldsAsync(ToolInvocation inv)
    {
        var scope = RequirementScope.Require(inv);
        var type = scope.CheckType(inv.Args.String("type"))[0];
        var project = scope.Project.Project;
        var list = await FieldCatalog.ReadAsync(scope.Client, scope.Project.Connection, scope.ProjectId, type, withValues: true, scope.Ct).ConfigureAwait(false);

        var builder = new ResponseBuilder(inv.ResponseBudget, "fields");
        var extra = new JsonObject
        {
            ["source"] = list.Source,
            ["type"] = type,
            ["requirementTypes"] = new JsonArray(scope.Types.Select(t => (JsonNode?)JsonValue.Create(t)).ToArray()),
            ["requirementTypesSource"] = (project.RequirementTypesSource ?? MappingSource.Auto) == MappingSource.Manual ? "manual" : "auto",
            ["linkRoles"] = new JsonArray((project.LinkRoles ?? []).Select(r => (JsonNode?)new JsonObject { ["id"] = r.Id, ["name"] = r.Name }).ToArray()),
        };
        builder.Reserve(ResponseBuilder.Size(extra));
        var added = 0;
        foreach (var f in list.Fields)
        {
            var o = new JsonObject
            {
                ["id"] = f.Id,
                ["name"] = f.Name,
                ["type"] = f.DataType,
                ["kind"] = f.Custom ? "custom" : "standard",
                ["required"] = f.Required,
            };
            if (f.AllowedValues is { Count: > 0 } values)
            {
                o["allowedValues"] = new JsonArray(values.Select(v => (JsonNode?)new JsonObject { ["id"] = v.Id, ["name"] = v.Name == v.Id ? null : v.Name }).ToArray());
            }

            if (!builder.TryAdd(o, f.Id))
            {
                break;
            }

            added++;
        }

        var more = added < list.Fields.Count;
        if (more)
        {
            builder.Notes.Add($"{list.Fields.Count - added} field(s) left out to fit the response budget");
        }

        var summary = $"{list.Fields.Count} field(s) of type {type} in {scope.ProjectId} (source: {list.Source}).";
        return new ToolOutput(builder.Build(summary, list.Fields.Count, more, extra: extra), added);
    }

    // ---------------------------------------------------------------- polarion_list_requirement_ids

    public static async Task<ToolOutput> ListRequirementIdsAsync(ToolInvocation inv)
    {
        var scope = RequirementScope.Require(inv);
        var args = inv.Args;
        var types = scope.CheckType(args.String("type"));
        var status = args.Strings("status");
        var query = args.String("query")?.Trim();
        var document = args.String("document")?.Trim();
        var outline = args.Bool("outline") ?? false;
        if (outline && string.IsNullOrEmpty(document))
        {
            throw new ToolArgumentException("outline needs document");
        }

        string? since = null;
        if (args.String("changedSince") is { Length: > 0 } changed)
        {
            WorkItemReader.RequireFeature(scope.Project, Feature.ChangedSince);
            if (!DateOnly.TryParseExact(changed.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                throw new ToolArgumentException($"changedSince “{changed}” is not a date in the form yyyy-mm-dd");
            }

            since = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        var terms = new List<string?>
        {
            RequirementScope.TypeTerm(types),
            status.Count == 0 ? null : $"status:({string.Join(' ', status.Select(RequirementScope.QueryValue))})",
            string.IsNullOrEmpty(query) ? null : $"({query})",
            since is null ? null : $"updated:[{since.Replace("-", "", StringComparison.Ordinal)} TO 30000101]",
        };
        var filter = RequirementScope.And(terms);
        var hash = Cursor.Hash("ids", scope.Project.Connection.ShortName, scope.ProjectId, string.Join(' ', types), string.Join(' ', status), query, since, document, outline ? "outline" : null);
        var cursor = Cursor.Decode(args.String("cursor"), hash);
        var builder = new ResponseBuilder(inv.ResponseBudget, "ids");
        var pageSize = Math.Min(scope.Client.PageSizeLimit, MaxIdPage);

        List<ListEntry> entries;
        int total;
        if (!string.IsNullOrEmpty(document))
        {
            WorkItemReader.RequireFeature(scope.Project, Feature.DocumentList);
            var all = await DocumentOutlineAsync(scope, document, filter).ConfigureAwait(false);
            total = all.Ids.Count;
            entries = PageEntries(all, (cursor.Page - 1) * pageSize, pageSize, cursor.Offset, outline);
        }
        else
        {
            var path = $"{PolarionPaths.WorkItems(scope.ProjectId)}?query={Uri.EscapeDataString(filter)}&{WorkItemReader.FieldsParam(["id"])}";
            var page = await scope.Client.GetPageAsync(path, cursor.Page, pageSize, scope.Ct).ConfigureAwait(false);
            entries = page.Items.Select(i => CapabilityDetector.Str(i, "id")).OfType<string>().Select(i => new ListEntry(WorkItemReader.ShortId(i))).Skip(cursor.Offset).ToList();
            total = page.TotalCount ?? ((cursor.Page - 1) * pageSize) + cursor.Offset + entries.Count;
        }

        string? nextCursor = null;
        var shown = 0;
        var pending = new List<ListEntry>();
        foreach (var entry in entries)
        {
            if (entry.Id is null)
            {
                pending.Add(entry);
                continue;
            }

            // A heading is only written together with the ID it leads to.
            var fits = true;
            var headings = new List<JsonNode>();
            foreach (var h in pending)
            {
                var node = new JsonObject { ["heading"] = h.Heading, ["level"] = h.Level };
                if (!builder.TryAdd(node, "outline"))
                {
                    fits = false;
                    break;
                }

                headings.Add(node);
            }

            if (!fits || !builder.TryAdd(JsonValue.Create(entry.Id)!, entry.Id))
            {
                builder.Remove(headings);
                nextCursor = new Cursor(cursor.Page, cursor.Offset + shown).Encode(hash);
                break;
            }

            pending.Clear();
            shown++;
        }

        var shownUntil = ((cursor.Page - 1) * pageSize) + cursor.Offset + shown;
        if (nextCursor is null && shownUntil < total && entries.Count > 0)
        {
            nextCursor = new Cursor(cursor.Page + 1).Encode(hash);
        }

        var from = ((cursor.Page - 1) * pageSize) + cursor.Offset + 1;
        var summary = shown == 0
            ? $"No requirement IDs{(total > 0 ? " on this page" : "")} in {scope.ProjectId} (total {total})."
            : $"Requirement IDs {from}–{from + shown - 1} of {total} in {scope.ProjectId}.";
        return new ToolOutput(builder.Build(summary, total, nextCursor is not null, nextCursor), shown);
    }

    /// <summary>An ID or a chapter heading in an answer list.</summary>
    private sealed record ListEntry(string? Id, string? Heading = null, int Level = 0);

    private sealed record DocumentOutline(List<ListEntry> Entries)
    {
        public List<string> Ids { get; } = Entries.Where(e => e.Id is not null).Select(e => e.Id!).ToList();
    }

    /// <summary>
    /// The entries of one page (design D3), starting <paramref name="offset"/> IDs into it. With the outline, the
    /// open chapters of the first ID come first, then each heading that has a requirement in its chapter.
    /// </summary>
    private static List<ListEntry> PageEntries(DocumentOutline doc, int pageStart, int pageSize, int offset, bool outline)
    {
        var first = pageStart + offset;
        var last = pageStart + pageSize;
        var result = new List<ListEntry>();
        var open = new List<ListEntry>();
        var idIndex = 0;
        for (var i = 0; i < doc.Entries.Count && idIndex < last; i++)
        {
            var e = doc.Entries[i];
            if (e.Id is not null)
            {
                if (idIndex >= first)
                {
                    if (idIndex == first)
                    {
                        result.AddRange(open);
                    }

                    result.Add(e);
                }

                idIndex++;
            }
            else if (!outline)
            {
                continue;
            }
            else if (idIndex < first)
            {
                open.RemoveAll(h => h.Level >= e.Level);
                if (HasIdInChapter(doc.Entries, i))
                {
                    open.Add(e);
                }
            }
            else if (HasIdInChapter(doc.Entries, i))
            {
                result.Add(e);
            }
        }

        return outline ? result : result.Where(e => e.Id is not null).ToList();
    }

    /// <summary>True if a requirement follows the heading before the next heading of the same or a higher level.</summary>
    private static bool HasIdInChapter(List<ListEntry> entries, int headingIndex)
    {
        for (var j = headingIndex + 1; j < entries.Count; j++)
        {
            if (entries[j].Id is not null)
            {
                return true;
            }

            if (entries[j].Level <= entries[headingIndex].Level)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Requirement IDs and chapter headings of a document in document order (design D1, D2): work item IDs
    /// from the document parts, filtered in chunks of 100 with the query. The parts are read with all fields,
    /// because Polarion otherwise leaves out type, content and the work item reference. Recomputed on every
    /// page; nothing is stored.
    /// </summary>
    private static async Task<DocumentOutline> DocumentOutlineAsync(RequirementScope scope, string document, string filter)
    {
        var slash = document.IndexOf('/');
        var (space, doc) = slash > 0 ? (document[..slash], document[(slash + 1)..]) : (PolarionPaths.DefaultSpace, document);
        PolarionPage parts;
        try
        {
            parts = await scope.Client.GetAllAsync(PolarionPaths.DocumentParts(scope.ProjectId, space, doc), MaxDocumentParts, scope.Ct, PartFields).ConfigureAwait(false);
        }
        catch (PolarionException ex) when (ex.Status == HttpStatusCode.NotFound)
        {
            throw new ToolArgumentException($"Unknown document “{document}” in {scope.ProjectId}. See polarion_list_documents (document = space/ID).");
        }

        var ordered = new List<ListEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in parts.Items)
        {
            if (CapabilityDetector.Attr(part, "type") == "heading")
            {
                // Chapters are work items too, but never requirements.
                if (HeadingOf(part) is { } heading)
                {
                    ordered.Add(heading);
                }

                continue;
            }

            if (part.TryGetProperty("relationships", out var rels) && rels.TryGetProperty("workItem", out var wi)
                && wi.TryGetProperty("data", out var data) && CapabilityDetector.Str(data, "id") is { } rid)
            {
                var segments = rid.Split('/');
                if ((segments.Length < 2 || string.Equals(segments[0], scope.ProjectId, StringComparison.OrdinalIgnoreCase)) && seen.Add(segments[^1]))
                {
                    ordered.Add(new ListEntry(segments[^1]));
                }
            }
        }

        var matched = new HashSet<string>(StringComparer.Ordinal);
        foreach (var chunk in ordered.Where(e => e.Id is not null).Select(e => e.Id!).Chunk(WorkItemReader.IdsPerQuery))
        {
            var q = RequirementScope.And([RequirementScope.IdTerm(chunk), filter]);
            var page = await scope.Client.GetAllAsync($"{PolarionPaths.WorkItems(scope.ProjectId)}?query={Uri.EscapeDataString(q)}&{WorkItemReader.FieldsParam(["id"])}", chunk.Length, scope.Ct).ConfigureAwait(false);
            matched.UnionWith(page.Items.Select(i => CapabilityDetector.Str(i, "id")).OfType<string>().Select(WorkItemReader.ShortId));
        }

        return new DocumentOutline(ordered.Where(e => e.Id is null || matched.Contains(e.Id)).ToList());
    }

    /// <summary>All fields of a document part; without them Polarion sends only the part IDs.</summary>
    public const string PartFields = "fields%5Bdocument_parts%5D=%40all";

    /// <summary>Level from the heading tag of the content (heading parts carry no level), else a level attribute, else 1.</summary>
    private static ListEntry? HeadingOf(JsonElement part)
    {
        var content = CapabilityDetector.Attr(part, "content");
        var text = HtmlText.ToText(content).ReplaceLineEndings(" ").Trim();
        if (text.Length == 0)
        {
            return null;
        }

        var level = 1;
        if (content is not null && HeadingTag().Match(content) is { Success: true } m)
        {
            level = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        }
        else if (part.TryGetProperty("attributes", out var at) && at.TryGetProperty("level", out var l) && l.TryGetInt32(out var n) && n > 0)
        {
            level = n;
        }

        return new ListEntry(null, text, level);
    }

    [GeneratedRegex(@"<h([1-6])[\s>]", RegexOptions.IgnoreCase)]
    private static partial Regex HeadingTag();

    // ---------------------------------------------------------------- polarion_get_requirements

    public static async Task<ToolOutput> GetRequirementsAsync(ToolInvocation inv)
    {
        var scope = RequirementScope.Require(inv);
        var ids = Ids(inv.Args);
        var asked = inv.Args.Strings("fields");
        var all = asked.Any(f => string.Equals(f, "all", StringComparison.OrdinalIgnoreCase) || f == "@all");
        var fields = all ? [] : asked.Count == 0 ? [.. DefaultFields] : asked.Where(f => f != "id").Distinct(StringComparer.Ordinal).ToList();

        if (!all && asked.Count > 0)
        {
            // Validate before reading anything (spec "Unknown field").
            var known = await FieldCatalog.ReadForValidationAsync(scope.Client, scope.Project.Connection, scope.ProjectId, scope.Types, scope.Ct).ConfigureAwait(false);
            var valid = new HashSet<string>(known.Fields.Select(f => f.Id), StringComparer.Ordinal);
            valid.UnionWith(DefaultFields);
            if (fields.FirstOrDefault(f => !valid.Contains(f)) is { } unknown)
            {
                throw new ToolArgumentException($"Unknown field “{unknown}”. Fields: {string.Join(", ", valid.Order(StringComparer.Ordinal))}");
            }
        }

        var read = await WorkItemReader.ReadAsync(scope.Client, scope.ProjectId, ids, scope.Types, all ? ["@all"] : fields, scope.BulkRead, scope.Ct).ConfigureAwait(false);
        var builder = new ResponseBuilder(inv.ResponseBudget, "requirements");
        builder.Notes.AddRange(read.Notes());
        var wanted = ids.Where(read.Found.ContainsKey).ToList();
        builder.Reserve(wanted.Sum(id => id.Length + 3) + 20);
        var remaining = new List<string>();
        foreach (var id in wanted)
        {
            if (remaining.Count > 0)
            {
                remaining.Add(id);
                continue;
            }

            var item = read.Found[id];
            var o = new JsonObject { ["id"] = id };
            foreach (var f in all ? WorkItemReader.FieldNames(item).Where(f => f != "id").Distinct(StringComparer.Ordinal) : fields)
            {
                o[f] = WorkItemReader.FieldValue(item, f);
            }

            if (!builder.TryAdd(o, id))
            {
                remaining.Add(id);
            }
        }

        var summary = $"{builder.Count} requirement(s) of {ids.Count} ID(s) in {scope.ProjectId}" + (remaining.Count > 0 ? $"; {remaining.Count} more in remainingIds." : ".");
        return new ToolOutput(builder.Build(summary, wanted.Count, remaining.Count > 0, remainingIds: remaining), builder.Count);
    }

    // ---------------------------------------------------------------- polarion_get_links

    internal sealed record Link(string Role, string Direction, string Project, string Id);

    public static async Task<ToolOutput> GetLinksAsync(ToolInvocation inv)
    {
        var scope = RequirementScope.Require(inv);
        WorkItemReader.RequireFeature(scope.Project, Feature.Links);
        var ids = Ids(inv.Args);
        var direction = (inv.Args.String("direction") ?? "both").Trim().ToLowerInvariant();
        if (direction is not ("out" or "in" or "both"))
        {
            throw new ToolArgumentException($"Unknown direction “{direction}”. Use out, in or both.");
        }

        var roles = CheckRoles(scope, inv.Args.Strings("roles"));
        var ct = scope.Ct;
        var read = await WorkItemReader.ReadAsync(scope.Client, scope.ProjectId, ids, scope.Types, ["title", "linkedWorkItems"], scope.BulkRead, ct).ConfigureAwait(false);
        var notes = new List<string>(read.Notes());
        var requirements = ids.Where(read.Found.ContainsKey).ToList();
        var links = requirements.ToDictionary(id => id, _ => new List<Link>(), StringComparer.Ordinal);

        if (direction is "out" or "both")
        {
            foreach (var id in requirements)
            {
                var item = read.Found[id];
                var outgoing = OutgoingFromRelationship(item);
                if (outgoing is null)
                {
                    var page = await scope.Client.GetAllAsync(PolarionPaths.LinkedWorkItems(scope.ProjectId, id), 10_000, ct).ConfigureAwait(false);
                    outgoing = page.Items.Select(l => ParseLink(l, "out")).OfType<Link>().ToList();
                }

                links[id].AddRange(outgoing);
            }
        }

        var sources = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (direction is "in" or "both" && requirements.Count > 0)
        {
            try
            {
                var wanted = new HashSet<string>(requirements, StringComparer.Ordinal);
                foreach (var chunk in requirements.Chunk(WorkItemReader.IdsPerQuery))
                {
                    var q = $"linkedWorkItems:({string.Join(' ', chunk.Select(RequirementScope.QueryValue))})";
                    var page = await scope.Client.GetAllAsync($"{PolarionPaths.WorkItems(scope.ProjectId)}?query={Uri.EscapeDataString(q)}&{WorkItemReader.FieldsParam(["type", "title", "linkedWorkItems"])}", MaxIncoming, ct).ConfigureAwait(false);
                    foreach (var source in page.Items)
                    {
                        if (CapabilityDetector.Str(source, "id") is not { } rid)
                        {
                            continue;
                        }

                        var sourceId = WorkItemReader.ShortId(rid);
                        sources[sourceId] = source;
                        foreach (var l in OutgoingFromRelationship(source) ?? [])
                        {
                            if (string.Equals(l.Project, scope.ProjectId, StringComparison.OrdinalIgnoreCase) && wanted.Contains(l.Id)
                                && !links[l.Id].Any(x => x.Direction == "in" && x.Id == sourceId && x.Role == l.Role))
                            {
                                links[l.Id].Add(new Link(l.Role, "in", scope.ProjectId, sourceId));
                            }
                        }
                    }
                }
            }
            catch (PolarionException ex) when (!ex.IsUnauthorized && ex.Status is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable))
            {
                notes.Add("incoming links not supported by this instance");
            }
        }

        // Filter by role, then resolve the targets: type and title, or left out without read access.
        foreach (var id in requirements)
        {
            links[id] = [.. links[id].Where(l => roles is null || roles.Contains(l.Role))];
        }

        var details = await TargetDetailsAsync(scope, links.Values.SelectMany(l => l).Where(l => l.Direction == "out"), sources).ConfigureAwait(false);
        var builder = new ResponseBuilder(inv.ResponseBudget, "requirements");
        builder.Notes.AddRange(notes);
        builder.Reserve(requirements.Sum(id => id.Length + 3) + 200);
        var leftOut = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var remaining = new List<string>();
        foreach (var id in requirements)
        {
            if (remaining.Count > 0)
            {
                remaining.Add(id);
                continue;
            }

            var item = read.Found[id];
            var shown = new JsonArray();
            var hidden = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in links[id])
            {
                var key = Key(l.Project, l.Id);
                if (details.Hidden.Contains(l.Project) && l.Direction == "out")
                {
                    hidden[l.Project] = hidden.GetValueOrDefault(l.Project) + 1;
                    continue;
                }

                details.Items.TryGetValue(key, out var target);
                shown.Add(new JsonObject
                {
                    ["role"] = l.Role,
                    ["direction"] = l.Direction,
                    ["id"] = l.Id,
                    ["project"] = string.Equals(l.Project, scope.ProjectId, StringComparison.OrdinalIgnoreCase) ? null : l.Project,
                    ["type"] = target?.Type,
                    ["title"] = target?.Title,
                });
            }

            var o = new JsonObject { ["id"] = id, ["title"] = WorkItemReader.FieldValue(item, "title"), ["links"] = shown };
            if (!builder.TryAdd(o, id))
            {
                remaining.Add(id);
                continue;
            }

            foreach (var (project, count) in hidden)
            {
                leftOut[project] = leftOut.GetValueOrDefault(project) + count;
            }
        }

        builder.Notes.AddRange(leftOut.Select(kv => $"{kv.Key}: no read access – {kv.Value} {(kv.Value == 1 ? "link" : "links")} left out"));
        var summary = $"Links of {builder.Count} requirement(s) in {scope.ProjectId} (direction: {direction})" + (remaining.Count > 0 ? $"; {remaining.Count} more in remainingIds." : ".");
        return new ToolOutput(builder.Build(summary, requirements.Count, remaining.Count > 0, remainingIds: remaining), builder.Count);
    }

    private static HashSet<string>? CheckRoles(RequirementScope scope, IReadOnlyList<string> roles)
    {
        if (roles.Count == 0)
        {
            return null;
        }

        var known = scope.Project.Project.LinkRoles;
        if (known is { Count: > 0 })
        {
            foreach (var r in roles)
            {
                if (!known.Any(k => string.Equals(k.Id, r, StringComparison.Ordinal)))
                {
                    throw new ToolArgumentException($"Unknown role “{r}” in {scope.ProjectId}. Link roles: {string.Join(", ", known.Select(k => k.Id))}");
                }
            }
        }

        return new HashSet<string>(roles, StringComparer.Ordinal);
    }

    private static string Key(string project, string id) => project.ToUpperInvariant() + "/" + id;

    /// <summary>Outgoing links from the linkedWorkItems relationship; null when the item does not carry it.</summary>
    internal static List<Link>? OutgoingFromRelationship(JsonElement item)
    {
        if (!item.TryGetProperty("relationships", out var rels) || rels.ValueKind != JsonValueKind.Object
            || !rels.TryGetProperty("linkedWorkItems", out var lw) || !lw.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        return data.EnumerateArray().Select(l => ParseLink(l, "out")).OfType<Link>().ToList();
    }

    /// <summary>A linked work item resource: id "PROJ/WI/role/TPROJ/TWI", or role attribute and workItem relationship.</summary>
    internal static Link? ParseLink(JsonElement l, string direction)
    {
        var id = CapabilityDetector.Str(l, "id");
        if (id is not null && id.Split('/') is { Length: 5 } p)
        {
            return new Link(p[2], direction, p[3], p[4]);
        }

        var role = CapabilityDetector.Attr(l, "role");
        if (role is not null && l.TryGetProperty("relationships", out var rels) && rels.TryGetProperty("workItem", out var wi)
            && wi.TryGetProperty("data", out var data) && CapabilityDetector.Str(data, "id") is { } target && target.Split('/') is { Length: 2 } t)
        {
            return new Link(role, direction, t[0], t[1]);
        }

        return null;
    }

    private sealed record Target(string? Type, string? Title);

    private sealed record Targets(Dictionary<string, Target> Items, HashSet<string> Hidden);

    /// <summary>
    /// Type and title of the link targets, read in bulk per target project. Targets in projects that
    /// are hidden, not readable, unknown or answer 403 go to <see cref="Targets.Hidden"/>.
    /// </summary>
    private static async Task<Targets> TargetDetailsAsync(RequirementScope scope, IEnumerable<Link> outgoing, Dictionary<string, JsonElement> sources)
    {
        var items = new Dictionary<string, Target>(StringComparer.Ordinal);
        var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, source) in sources)
        {
            items[Key(scope.ProjectId, id)] = new Target(CapabilityDetector.Attr(source, "type"), WorkItemReader.FieldValue(source, "title")?.GetValue<string>());
        }

        foreach (var group in outgoing.GroupBy(l => l.Project, StringComparer.OrdinalIgnoreCase))
        {
            var project = scope.Project.Connection.FindProject(group.Key);
            if (project is null || !project.IsOffered)
            {
                hidden.Add(group.Key);
                continue;
            }

            var ids = group.Select(l => l.Id).Where(id => !items.ContainsKey(Key(group.Key, id))).Distinct(StringComparer.Ordinal).ToList();
            if (ids.Count == 0)
            {
                continue;
            }

            try
            {
                var read = await WorkItemReader.ReadAsync(scope.Client, project.Id, ids, null, ["title"], scope.BulkRead, scope.Ct).ConfigureAwait(false);
                foreach (var (id, item) in read.Found)
                {
                    items[Key(group.Key, id)] = new Target(CapabilityDetector.Attr(item, "type"), WorkItemReader.FieldValue(item, "title")?.GetValue<string>());
                }
            }
            catch (PolarionException ex) when (ex.Status == HttpStatusCode.Forbidden)
            {
                hidden.Add(group.Key);
            }
        }

        return new Targets(items, hidden);
    }

    // ---------------------------------------------------------------- shared

    private static List<string> Ids(ToolArgs args)
    {
        var ids = WorkItemReader.NormalizeIds(args.Strings("ids"));
        if (ids.Count == 0)
        {
            throw new ToolArgumentException("Parameter “ids” is missing.");
        }

        if (ids.Count > MaxIds)
        {
            throw new ToolArgumentException($"At most {MaxIds} IDs per call");
        }

        return ids;
    }
}
