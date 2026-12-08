using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Core.Tools;

/// <summary>A field of a work item type as <c>polarion_list_fields</c> reports it.</summary>
/// <param name="Required">"yes", "no" or "?" (not known from a sample).</param>
public sealed record FieldInfo(string Id, string Name, string DataType, bool? Custom, string Required, IReadOnlyList<NamedValue>? AllowedValues = null);

/// <summary>The field list of a type and where it came from (design D6).</summary>
public sealed record FieldList(IReadOnlyList<FieldInfo> Fields, string Source)
{
    public bool Has(string id) => Fields.Any(f => string.Equals(f.Id, id, StringComparison.Ordinal));
}

/// <summary>
/// Determines the fields of a requirement type: from getFieldsMetadata (Polarion 2512 and later) or,
/// without it, from the <c>@all</c> fields of up to 20 requirements of the type.
/// </summary>
public static partial class FieldCatalog
{
    public const int SampleSize = 20;
    private const int MaxOptionCalls = 30;

    /// <summary>Polarion's standard work item fields; every other field is custom.</summary>
    public static readonly IReadOnlySet<string> StandardFields = new HashSet<string>(StringComparer.Ordinal)
    {
        "id", "title", "description", "type", "status", "severity", "priority", "resolution", "author", "assignee",
        "created", "updated", "dueDate", "plannedStart", "plannedEnd", "initialEstimate", "remainingEstimate",
        "timeSpent", "outlineNumber", "hyperlinks", "location", "resolvedOn", "categories", "plannedIn", "project",
    };

    /// <summary>Fields every work item has, listed even when no sampled requirement sets them.</summary>
    private static readonly (string Id, string Name, string Type)[] BaseFields =
    [
        ("title", "Title", "string"), ("description", "Description", "text"), ("type", "Type", "enum"),
        ("status", "Status", "enum"), ("updated", "Updated", "date-time"),
    ];

    private static readonly IReadOnlySet<string> StandardChoiceFields = new HashSet<string>(StringComparer.Ordinal)
    {
        "type", "status", "severity", "priority", "resolution",
    };

    public static async Task<FieldList> LoadAsync(PolarionClient client, ProjectContext project, string type, bool withOptions, CancellationToken ct)
    {
        var p = Uri.EscapeDataString(project.Project.Id);
        if (project.Connection.Detection is { } d && d[Feature.FieldsMetadata] == FeatureState.Yes)
        {
            var path = d.FieldsMetadataScope == "project"
                ? $"/projects/{p}/workitems/actions/getFieldsMetadata?targetType={Uri.EscapeDataString(type)}"
                : $"/actions/getFieldsMetadata?resourceType=workitems&targetType={Uri.EscapeDataString(type)}";
            var fromMetadata = await FromMetadataAsync(client, path, ct).ConfigureAwait(false);
            if (fromMetadata is not null)
            {
                var withValues = withOptions ? await AddOptionsAsync(client, p, fromMetadata, f => f.DataType == "enum", ct).ConfigureAwait(false) : fromMetadata;
                return new FieldList(withValues, "fields metadata");
            }
        }

        var query = Uri.EscapeDataString($"type:({Query.Value(type)})");
        var sample = await client.GetPageAsync($"/projects/{p}/workitems?query={query}&fields%5Bworkitems%5D=%40all", 1, SampleSize, ct).ConfigureAwait(false);
        var fields = FromSample(sample.Items);
        if (withOptions)
        {
            fields = await AddOptionsAsync(client, p, fields, f => f.DataType == "enum" || f.DataType == "choice?", ct).ConfigureAwait(false);
        }

        // "choice?" only marks candidates for the options call; without options they are strings.
        fields = fields.Select(f => f.DataType == "choice?" ? f with { DataType = "string" } : f).ToList();
        return new FieldList(fields, $"sample of {sample.Items.Count} requirements");
    }

    private static async Task<List<FieldInfo>?> FromMetadataAsync(PolarionClient client, string path, CancellationToken ct)
    {
        var raw = await client.GetRawAsync(path + "&page%5Bsize%5D=" + Math.Min(client.PageSizeLimit, 1000), ct).ConfigureAwait(false);
        if (raw.Status == HttpStatusCode.Unauthorized)
        {
            throw client.Map(raw.Status, raw.Body);
        }

        if (raw.Status != HttpStatusCode.OK)
        {
            return null;
        }

        using var doc = JsonDocument.Parse(raw.Body);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var list = new List<FieldInfo>();
        foreach (var e in data.EnumerateArray())
        {
            var id = CapabilityDetector.Str(e, "id") ?? CapabilityDetector.Attr(e, "id");
            if (string.IsNullOrEmpty(id))
            {
                continue;
            }

            var a = e.TryGetProperty("attributes", out var attrs) ? attrs : e;
            var name = CapabilityDetector.Str(a, "label") ?? CapabilityDetector.Str(a, "name") ?? id;
            var dataType = CapabilityDetector.Str(a, "type") ?? CapabilityDetector.Str(a, "fieldType") ?? "unknown";
            var custom = Bool(a, "custom") ?? Bool(a, "isCustom") ?? !StandardFields.Contains(id);
            var required = Bool(a, "required") ?? Bool(a, "isRequired");
            list.Add(new FieldInfo(id, name, dataType, custom, required switch { true => "yes", false => "no", null => "?" }));
        }

        return list;
    }

    internal static List<FieldInfo> FromSample(IReadOnlyList<JsonElement> items)
    {
        var fields = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
        foreach (var (id, name, type) in BaseFields)
        {
            fields[id] = new FieldInfo(id, name, type, false, "?");
        }

        foreach (var item in items)
        {
            if (!item.TryGetProperty("attributes", out var attrs) || attrs.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var prop in attrs.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Null || (fields.TryGetValue(prop.Name, out var known) && known.DataType != "unknown"))
                {
                    continue;
                }

                var standard = StandardFields.Contains(prop.Name);
                var dataType = StandardChoiceFields.Contains(prop.Name) ? "enum" : InferType(prop.Value);
                fields[prop.Name] = new FieldInfo(prop.Name, Title(prop.Name), dataType, !standard, "?");
            }
        }

        return fields.Values.OrderBy(f => f.Custom).ThenBy(f => f.Id, StringComparer.Ordinal).ToList();
    }

    private static async Task<List<FieldInfo>> AddOptionsAsync(PolarionClient client, string escapedProject, List<FieldInfo> fields, Func<FieldInfo, bool> candidate, CancellationToken ct)
    {
        var result = new List<FieldInfo>(fields);
        var tasks = fields
            .Select((f, i) => (f, i))
            .Where(x => candidate(x.f))
            .Take(MaxOptionCalls)
            .Select(async x =>
            {
                var options = await TypeDetector.OptionsAsync(client, $"/projects/{escapedProject}/workitems/fields/{Uri.EscapeDataString(x.f.Id)}/actions/getAvailableOptions", ct).ConfigureAwait(false);
                return (x.i, options);
            });
        foreach (var (i, options) in await Task.WhenAll(tasks).ConfigureAwait(false))
        {
            if (options is not null)
            {
                result[i] = result[i] with { DataType = "enum", AllowedValues = options };
            }
        }

        return result;
    }

    private static string InferType(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.True or JsonValueKind.False => "boolean",
        JsonValueKind.Number => "number",
        JsonValueKind.Array => "list",
        JsonValueKind.Object when CapabilityDetector.Str(v, "type") is { } t && t.StartsWith("text/", StringComparison.Ordinal) => "text",
        JsonValueKind.Object => "object",
        JsonValueKind.String when DateTimeValue().IsMatch(v.GetString()!) => "date-time",
        JsonValueKind.String when DateValue().IsMatch(v.GetString()!) => "date",
        JsonValueKind.String when ChoiceLike().IsMatch(v.GetString()!) => "choice?",
        _ => "string",
    };

    private static bool? Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    /// <summary>"plannedStart" → "Planned start" (name guess for sampled fields).</summary>
    private static string Title(string id)
    {
        var words = RequirementMapping.Words(id).ToList();
        if (words.Count == 0)
        {
            return id;
        }

        var text = string.Join(' ', words);
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}")]
    private static partial Regex DateTimeValue();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex DateValue();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_.\-]{0,39}$")]
    private static partial Regex ChoiceLike();
}
