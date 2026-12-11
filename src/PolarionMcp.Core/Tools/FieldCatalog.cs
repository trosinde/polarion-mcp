using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Core.Tools;

/// <summary>One field of a work item type as <c>polarion_list_fields</c> shows it.</summary>
public sealed record FieldInfo(string Id, string? Name, string DataType, bool Custom, string Required, IReadOnlyList<NamedValue>? AllowedValues = null);

/// <summary>A field list and where it came from ("fields metadata" or "sample of N requirements").</summary>
public sealed record FieldList(IReadOnlyList<FieldInfo> Fields, string Source);

/// <summary>
/// The fields of a requirement type (design D6): from getFieldsMetadata where the instance offers
/// it (Polarion 2512 and later), otherwise derived from up to 20 sample requirements.
/// </summary>
public static partial class FieldCatalog
{
    public const int SampleSize = 20;

    /// <summary>Polarion standard work item fields with their data types.</summary>
    public static readonly IReadOnlyDictionary<string, (string Name, string Type)> Standard = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
    {
        ["id"] = ("ID", "string"),
        ["title"] = ("Title", "string"),
        ["type"] = ("Type", "enum"),
        ["status"] = ("Status", "enum"),
        ["description"] = ("Description", "text/html"),
        ["priority"] = ("Priority", "enum"),
        ["severity"] = ("Severity", "enum"),
        ["resolution"] = ("Resolution", "enum"),
        ["created"] = ("Created", "datetime"),
        ["updated"] = ("Updated", "datetime"),
        ["resolvedOn"] = ("Resolved on", "datetime"),
        ["dueDate"] = ("Due date", "date"),
        ["plannedStart"] = ("Planned start", "datetime"),
        ["plannedEnd"] = ("Planned end", "datetime"),
        ["initialEstimate"] = ("Initial estimate", "duration"),
        ["timeSpent"] = ("Time spent", "duration"),
        ["remainingEstimate"] = ("Remaining estimate", "duration"),
        ["outlineNumber"] = ("Outline number", "string"),
        ["hyperlinks"] = ("Hyperlinks", "list"),
        ["author"] = ("Author", "user"),
        ["assignee"] = ("Assignee", "user list"),
        ["project"] = ("Project", "project"),
        ["categories"] = ("Categories", "category list"),
        ["linkedWorkItems"] = ("Linked work items", "links"),
        ["backlinkedWorkItems"] = ("Backlinked work items", "links"),
        ["externallyLinkedWorkItems"] = ("External links", "links"),
        ["linkedRevisions"] = ("Linked revisions", "revision list"),
        ["linkedOslcResources"] = ("OSLC links", "links"),
        ["attachments"] = ("Attachments", "attachment list"),
        ["comments"] = ("Comments", "comment list"),
        ["approvals"] = ("Approvals", "approval list"),
        ["plannedIn"] = ("Planned in", "plan list"),
        ["watches"] = ("Watchers", "user list"),
        ["votes"] = ("Votes", "user list"),
        ["workRecords"] = ("Work records", "work record list"),
        ["module"] = ("Document", "document"),
        ["testSteps"] = ("Test steps", "table"),
    };

    /// <summary>Standard fields with allowed values (getAvailableOptions).</summary>
    private static readonly HashSet<string> StandardEnums = ["type", "status", "priority", "severity", "resolution"];

    /// <summary>
    /// Reads the field list of a type. <paramref name="withValues"/> false skips the options calls
    /// (the cheap form for field validation).
    /// </summary>
    public static async Task<FieldList> ReadAsync(PolarionClient client, Connection connection, string project, string type, bool withValues, CancellationToken ct)
    {
        if (connection.Detection is { } d && d[Feature.FieldsMetadata] == FeatureState.Yes)
        {
            var path = PolarionPaths.FieldsMetadata(d.FieldsMetadataScope ?? "project", project, type);
            var r = await client.GetRawAsync(path, ct).ConfigureAwait(false);
            if (r.Status == HttpStatusCode.OK && ParseMetadata(r.Body) is { Count: > 0 } meta)
            {
                if (withValues)
                {
                    meta = await WithValuesAsync(client, project, type, meta, f => f.DataType.Contains("enum", StringComparison.OrdinalIgnoreCase), ct).ConfigureAwait(false);
                }

                return new FieldList(meta, "fields metadata");
            }

            if (r.Status == HttpStatusCode.Unauthorized)
            {
                throw client.Map(r.Status, r.Body);
            }
        }

        return await SampleAsync(client, project, [type], withValues, ct).ConfigureAwait(false);
    }

    /// <summary>The field IDs valid for any of the types (validation in polarion_get_requirements).</summary>
    public static async Task<FieldList> ReadForValidationAsync(PolarionClient client, Connection connection, string project, IReadOnlyList<string> types, CancellationToken ct)
    {
        if (connection.Detection is { } d && d[Feature.FieldsMetadata] == FeatureState.Yes)
        {
            var all = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
            string? source = null;
            foreach (var type in types)
            {
                var list = await ReadAsync(client, connection, project, type, withValues: false, ct).ConfigureAwait(false);
                source ??= list.Source;
                foreach (var f in list.Fields)
                {
                    all.TryAdd(f.Id, f);
                }
            }

            return new FieldList([.. all.Values], source ?? "fields metadata");
        }

        return await SampleAsync(client, project, types, withValues: false, ct).ConfigureAwait(false);
    }

    private static async Task<FieldList> SampleAsync(PolarionClient client, string project, IReadOnlyList<string> types, bool withValues, CancellationToken ct)
    {
        var query = Uri.EscapeDataString(RequirementScope.TypeTerm(types));
        var page = await client.GetPageAsync($"{PolarionPaths.WorkItems(project)}?query={query}&{WorkItemReader.FieldsParam(["@all"])}", 1, SampleSize, ct).ConfigureAwait(false);
        var values = new Dictionary<string, List<JsonElement>>(StringComparer.Ordinal);
        var relations = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in page.Items.Take(SampleSize))
        {
            if (item.TryGetProperty("attributes", out var attrs) && attrs.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in attrs.EnumerateObject())
                {
                    if (!values.TryGetValue(p.Name, out var list))
                    {
                        values[p.Name] = list = [];
                    }

                    list.Add(p.Value);
                }
            }

            if (item.TryGetProperty("relationships", out var rels) && rels.ValueKind == JsonValueKind.Object)
            {
                relations.UnionWith(rels.EnumerateObject().Select(p => p.Name));
            }
        }

        var fields = new List<FieldInfo> { Info("id", []) };
        fields.AddRange(values.Where(kv => kv.Key != "id").Select(kv => Info(kv.Key, kv.Value)));
        fields.AddRange(relations.Where(r => !values.ContainsKey(r)).Select(r => Standard.TryGetValue(r, out var s)
            ? new FieldInfo(r, s.Name, s.Type, false, "?")
            : new FieldInfo(r, null, "reference", true, "?")));
        fields = [.. fields.OrderBy(f => f.Custom).ThenBy(f => f.Id, StringComparer.Ordinal)];

        if (withValues && types.Count == 1)
        {
            fields = await WithValuesAsync(client, project, types[0], fields,
                f => StandardEnums.Contains(f.Id) || (f.Custom && f.DataType == "enum"), ct).ConfigureAwait(false);
        }

        return new FieldList(fields, $"sample of {Math.Min(page.Items.Count, SampleSize)} requirements");
    }

    private static FieldInfo Info(string id, List<JsonElement> samples)
    {
        if (Standard.TryGetValue(id, out var s))
        {
            return new FieldInfo(id, s.Name, s.Type, false, "?");
        }

        return new FieldInfo(id, null, DataType(samples), true, "?");
    }

    /// <summary>The data type derived from sampled values.</summary>
    internal static string DataType(IReadOnlyList<JsonElement> samples)
    {
        var present = samples.Where(v => v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)).ToList();
        if (present.Count == 0)
        {
            return "unknown";
        }

        var v = present[0];
        switch (v.ValueKind)
        {
            case JsonValueKind.True or JsonValueKind.False:
                return "boolean";
            case JsonValueKind.Number:
                return present.All(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt64(out _)) ? "integer" : "float";
            case JsonValueKind.Array:
                return "list";
            case JsonValueKind.Object when v.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String:
                return t.GetString() switch
                {
                    "text/html" => "text/html",
                    "text/plain" => "text",
                    var other => other ?? "object",
                };
            case JsonValueKind.Object:
                return "object";
        }

        var strings = present.Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").ToList();
        if (strings.All(x => DateOnly.TryParseExact(x, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
        {
            return "date";
        }

        if (strings.All(x => x.Length >= 16 && DateTimeOffset.TryParse(x, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
        {
            return "datetime";
        }

        return strings.All(x => EnumLike().IsMatch(x)) ? "enum" : "string";
    }

    /// <summary>
    /// Fields of the metadata answer. The Siemens specification sends <c>data.attributes</c> and
    /// <c>data.relationships</c> as maps from field ID to label and type; list shapes are still
    /// accepted until the probe confirms the company instance.
    /// </summary>
    internal static List<FieldInfo> ParseMetadata(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        JsonElement list = default;
        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
            && data.TryGetProperty("attributes", out var map) && map.ValueKind == JsonValueKind.Object && !map.TryGetProperty("fields", out _))
        {
            var fromMap = new List<FieldInfo>();
            AddMapped(fromMap, map);
            if (data.TryGetProperty("relationships", out var rels) && rels.ValueKind == JsonValueKind.Object)
            {
                AddMapped(fromMap, rels);
            }

            return fromMap;
        }

        if (root.TryGetProperty("data", out data))
        {
            if (data.ValueKind == JsonValueKind.Array)
            {
                list = data;
            }
            else if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("attributes", out var a) && a.TryGetProperty("fields", out var f))
            {
                list = f;
            }
            else if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("fields", out var f2))
            {
                list = f2;
            }
        }

        if (list.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var fields = new List<FieldInfo>();
        foreach (var e in list.EnumerateArray())
        {
            var src = e.TryGetProperty("attributes", out var attrs) && attrs.ValueKind == JsonValueKind.Object ? attrs : e;
            var id = CapabilityDetector.Str(e, "id") ?? CapabilityDetector.Str(src, "id");
            if (string.IsNullOrEmpty(id))
            {
                continue;
            }

            var name = CapabilityDetector.Str(src, "name") ?? CapabilityDetector.Str(src, "label");
            var type = src.TryGetProperty("type", out var t)
                ? t.ValueKind == JsonValueKind.String ? t.GetString()
                : t.ValueKind == JsonValueKind.Object ? CapabilityDetector.Str(t, "kind") ?? CapabilityDetector.Str(t, "name") : null
                : null;
            var custom = Bool(src, "custom") ?? Bool(src, "isCustom") ?? !Standard.ContainsKey(id);
            var required = Bool(src, "required") ?? Bool(src, "isRequired");
            fields.Add(new FieldInfo(id, name, type ?? (Standard.TryGetValue(id, out var s) ? s.Type : "unknown"), custom,
                required is null ? "?" : required.Value ? "yes" : "no"));
        }

        return fields;
    }

    /// <summary>Adds the entries of a metadata map: key = field ID, value = {label, type: {kind}}.</summary>
    private static void AddMapped(List<FieldInfo> fields, JsonElement map)
    {
        foreach (var entry in map.EnumerateObject())
        {
            var e = entry.Value;
            if (e.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var id = entry.Name;
            var name = CapabilityDetector.Str(e, "label") ?? CapabilityDetector.Str(e, "name");
            var kind = e.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.Object ? CapabilityDetector.Str(t, "kind") : null;
            var type = Standard.TryGetValue(id, out var s) ? s.Type : kind switch
            {
                null => "unknown",
                "text-html" => "text/html",
                "text-plain" => "text",
                "date-time" => "datetime",
                _ => kind,
            };
            var required = Bool(e, "required") ?? Bool(e, "isRequired");
            fields.Add(new FieldInfo(id, name ?? (Standard.TryGetValue(id, out var n) ? n.Name : id), type,
                Bool(e, "custom") ?? Bool(e, "isCustom") ?? !Standard.ContainsKey(id), required is null ? "?" : required.Value ? "yes" : "no"));
        }
    }

    private static bool? Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    private static async Task<List<FieldInfo>> WithValuesAsync(PolarionClient client, string project, string type, IReadOnlyList<FieldInfo> fields, Func<FieldInfo, bool> isEnum, CancellationToken ct)
    {
        var result = fields.ToArray();
        var tasks = new List<Task>();
        for (var i = 0; i < result.Length; i++)
        {
            if (!isEnum(result[i]))
            {
                continue;
            }

            var index = i;
            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    var page = await client.GetAllAsync(PolarionPaths.FieldOptions(project, result[index].Id, type), 1000, ct).ConfigureAwait(false);
                    var options = TypeDetector.Options(page);
                    if (options.Count > 0)
                    {
                        result[index] = result[index] with { AllowedValues = options };
                    }
                }
                catch (PolarionException ex) when (!ex.IsUnauthorized)
                {
                    // No allowed values for this field (not an enum after all, or not offered).
                }
            }, ct));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return [.. result];
    }

    /// <summary>Allowed values of a field for one type (getAvailableOptions); null when the instance offers none.</summary>
    public static async Task<IReadOnlyList<NamedValue>?> OptionsAsync(PolarionClient client, string project, string field, string type, CancellationToken ct)
    {
        try
        {
            var page = await client.GetAllAsync(PolarionPaths.FieldOptions(project, field, type), 1000, ct).ConfigureAwait(false);
            var options = TypeDetector.Options(page);
            return options.Count > 0 ? options : null;
        }
        catch (PolarionException ex) when (!ex.IsUnauthorized)
        {
            return null;
        }
    }

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,40}$")]
    private static partial Regex EnumLike();
}
