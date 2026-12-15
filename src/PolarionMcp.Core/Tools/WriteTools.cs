using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Infrastructure;
using PolarionMcp.Core.Ipc;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Core.Tools;

/// <summary>
/// Phase 2: <c>polarion_update_fields</c> changes field values of existing requirements (spec write-fields).
/// Preview first for packages (dryRun, preview ID), overwrite protection through the "updated" value the AI
/// read, approval with every change, undo data in the <see cref="WriteJournal"/>.
/// </summary>
public static class WriteTools
{
    public const string UpdateFieldsName = "polarion_update_fields";

    /// <summary>Longest value a preview or a result shows; the approval window cuts at 200.</summary>
    public const int MaxShownValue = 500;

    /// <summary>Fields Polarion maintains itself, or that decide what a requirement is: never written.</summary>
    public static readonly IReadOnlySet<string> ReadOnlyFields = new HashSet<string>(StringComparer.Ordinal)
    {
        "id", "type", "project", "created", "updated", "author", "resolvedOn", "outlineNumber", "module",
    };

    /// <summary>Data types the tool can write; references, lists, links and tables stay read-only.</summary>
    public static readonly IReadOnlySet<string> WritableTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "string", "text", "text/plain", "text/html", "enum", "boolean", "integer", "float", "date", "datetime",
    };

    public static bool IsWritable(FieldInfo f) => !ReadOnlyFields.Contains(f.Id) && WritableTypes.Contains(f.DataType);

    /// <summary>A call without dryRun changes data when it holds one requirement, or dryRun is false.</summary>
    public static bool ChangesData(ToolArgs args) => !(args.Bool("dryRun") ?? CountChanges(args) > 1);

    private static int CountChanges(ToolArgs args) =>
        args.Raw("changes") is { ValueKind: JsonValueKind.Array } a ? a.GetArrayLength() : 0;

    public static string Describe(ToolArgs args)
    {
        var n = CountChanges(args);
        return $"change {n} requirement{(n == 1 ? "" : "s")}";
    }

    // ------------------------------------------------------------------ parsing

    internal sealed record RequestedChange(string Id, string Updated, IReadOnlyList<(string Field, JsonElement Value)> Fields);

    internal static List<RequestedChange> ParseChanges(ToolArgs args, int limit)
    {
        if (args.Raw("changes") is not { ValueKind: JsonValueKind.Array } array || array.GetArrayLength() == 0)
        {
            throw new ToolArgumentException("Parameter “changes” is missing: a list of {id, updated, fields}.");
        }

        if (array.GetArrayLength() > limit)
        {
            throw new ToolArgumentException($"At most {limit} requirements per call (settings.json writeLimit); got {array.GetArrayLength()}. Split the job.");
        }

        var result = new List<RequestedChange>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in array.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object)
            {
                throw new ToolArgumentException("Each entry of “changes” must be an object {id, updated, fields}.");
            }

            var id = e.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                ? WorkItemReader.ShortId(idEl.GetString()!.Trim())
                : throw new ToolArgumentException("An entry of “changes” has no “id”.");
            if (id.Length == 0 || !seen.Add(id))
            {
                throw new ToolArgumentException(id.Length == 0 ? "An entry of “changes” has an empty “id”." : $"{id} appears twice in “changes”.");
            }

            var updated = e.TryGetProperty("updated", out var u) && u.ValueKind == JsonValueKind.String && u.GetString() is { Length: > 0 } us
                ? us
                : throw new ToolArgumentException($"{id}: “updated” is missing – pass the value polarion_get_requirements returned, so a newer change is not overwritten.");
            if (!e.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Object || !fields.EnumerateObject().Any())
            {
                throw new ToolArgumentException($"{id}: “fields” is missing or empty: an object field ID → new value.");
            }

            result.Add(new RequestedChange(id, updated, [.. fields.EnumerateObject().Select(p => (p.Name, p.Value.Clone()))]));
        }

        return result;
    }

    // ------------------------------------------------------------------ handler

    private sealed record PlannedField(string Field, string DataType, JsonNode? Old, JsonNode? New, string? OldText, string? NewText);

    private sealed record PlannedItem(string Id, List<PlannedField> Fields);

    public static async Task<ToolOutput> UpdateFieldsAsync(ToolInvocation inv)
    {
        var scope = RequirementScope.Require(inv);
        var ct = scope.Ct;
        var changes = ParseChanges(inv.Args, inv.WriteLimit);
        var dryRun = inv.Args.Bool("dryRun") ?? changes.Count > 1;
        var previewId = inv.Args.String("previewId");

        // Field IDs: known, writable.
        var catalog = await FieldCatalog.ReadForValidationAsync(scope.Client, scope.Project.Connection, scope.ProjectId, scope.Types, ct).ConfigureAwait(false);
        var byId = catalog.Fields.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var writable = catalog.Fields.Where(IsWritable).Select(f => f.Id).Order(StringComparer.Ordinal).ToList();
        foreach (var field in changes.SelectMany(c => c.Fields.Select(f => f.Field)).Distinct(StringComparer.Ordinal))
        {
            if (!byId.TryGetValue(field, out var info))
            {
                throw new ToolArgumentException($"Unknown field “{field}” in {scope.ProjectId}. Writable fields: {string.Join(", ", writable)}");
            }

            if (!IsWritable(info))
            {
                throw new ToolArgumentException($"Field “{field}” ({info.DataType}) cannot be written. Writable fields: {string.Join(", ", writable)}");
            }
        }

        var fieldIds = changes.SelectMany(c => c.Fields.Select(f => f.Field)).Distinct(StringComparer.Ordinal).ToList();
        var read = await WorkItemReader.ReadAsync(scope.Client, scope.ProjectId, [.. changes.Select(c => c.Id)], scope.Types,
            [.. fieldIds, "updated", "type"], scope.BulkRead, ct).ConfigureAwait(false);

        var options = new Dictionary<(string Field, string Type), IReadOnlyList<NamedValue>?>();
        var planned = new List<PlannedItem>();
        var skipped = new List<object>();
        var failed = new List<object>();
        foreach (var change in changes)
        {
            if (read.NotFound.Contains(change.Id))
            {
                failed.Add(new { id = change.Id, error = "not found" });
                continue;
            }

            if (read.NotRequirement.Contains(change.Id))
            {
                failed.Add(new { id = change.Id, error = "not a requirement" });
                continue;
            }

            var item = read.Found[change.Id];
            var current = WorkItemReader.FieldValue(item, "updated")?.ToString();
            if (!SameTime(current, change.Updated))
            {
                skipped.Add(new { id = change.Id, reason = $"changed since you read it (updated {current}) – read it again" });
                continue;
            }

            var type = CapabilityDetector.Attr(item, "type") ?? "";
            var fields = new List<PlannedField>();
            foreach (var (field, value) in change.Fields)
            {
                var info = byId[field];
                var newNode = await ToPolarionAsync(scope, info, type, change.Id, value, options, ct).ConfigureAwait(false);
                var oldNode = RawAttribute(item, field);
                var oldText = DisplayText(oldNode);
                var newText = DisplayText(newNode);
                if (string.Equals(oldText ?? "", newText ?? "", StringComparison.Ordinal))
                {
                    continue;
                }

                fields.Add(new PlannedField(field, info.DataType, oldNode, newNode, oldText, newText));
            }

            if (fields.Count == 0)
            {
                skipped.Add(new { id = change.Id, reason = "no change: the fields already have these values" });
                continue;
            }

            planned.Add(new PlannedItem(change.Id, fields));
        }

        var expectedPreview = PreviewId(scope.ProjectId, changes);
        if (dryRun)
        {
            var preview = new
            {
                summary = $"Preview, nothing changed: {Plural(planned.Count, "requirement")} would change, {skipped.Count} skipped, {failed.Count} failed. To apply, call again with the same changes, dryRun false and previewId.",
                previewId = planned.Count > 0 ? expectedPreview : null,
                changes = planned.SelectMany(p => p.Fields.Select(f => new { id = p.Id, field = f.Field, old = Cut(f.OldText), @new = Cut(f.NewText) })).ToList(),
                skipped,
                failed,
            };
            return new ToolOutput(Serialize(preview), planned.Count) { Result = $"preview {planned.Count}", ItemIds = [.. planned.Select(p => p.Id)], FieldIds = fieldIds };
        }

        if (planned.Count == 0)
        {
            var nothing = new { summary = $"Nothing changed: {skipped.Count} skipped, {failed.Count} failed.", skipped, failed };
            return new ToolOutput(Serialize(nothing), 0) { Result = "nothing to change" };
        }

        if (changes.Count > 1 && !string.Equals(previewId, expectedPreview, StringComparison.Ordinal))
        {
            throw new ToolArgumentException(previewId is null
                ? "Several requirements: run with dryRun true first and pass the previewId of that answer."
                : "previewId does not match these changes – run dryRun again with exactly the changes you want to apply.");
        }

        await inv.ConfirmAsync(
            $"change {Plural(planned.Count, "requirement")}",
            [.. planned.SelectMany(p => p.Fields.Select(f => ApprovalChange.Of(p.Id, f.Field, f.OldText, f.NewText)))]).ConfigureAwait(false);

        var writer = new PolarionWriter(scope.Client, scope.Invocation.RightOutcome);
        var done = new List<PlannedItem>();
        string? stop = null;
        foreach (var p in planned)
        {
            if (stop is not null)
            {
                skipped.Add(new { id = p.Id, reason = "not attempted: " + stop });
                continue;
            }

            try
            {
                var attrs = new JsonObject();
                foreach (var f in p.Fields)
                {
                    attrs[f.Field] = f.New?.DeepClone();
                }

                await writer.UpdateWorkItemAsync(scope.ProjectId, p.Id, attrs, ct).ConfigureAwait(false);
                done.Add(p);
            }
            catch (PolarionException ex) when (!ex.IsUnauthorized)
            {
                failed.Add(new { id = p.Id, error = ex.Message });
                if (ex.Status == HttpStatusCode.Forbidden)
                {
                    stop = ex.Message;
                }
            }
        }

        var jobId = done.Count > 0 ? await JournalAsync(inv, scope, done, ct).ConfigureAwait(false) : null;
        var result = new
        {
            summary = $"{done.Count} updated, {skipped.Count} skipped, {failed.Count} failed." + (jobId is null ? "" : $" Job {jobId} (can be undone in Polarion MCP Manager)."),
            jobId,
            updated = done.Select(p => p.Id).ToList(),
            skipped,
            failed,
        };
        return new ToolOutput(Serialize(result), done.Count)
        {
            Result = failed.Count == 0 ? $"OK: {done.Count} updated" : $"{done.Count} updated, {failed.Count} failed",
            JobId = jobId,
            ItemIds = [.. done.Select(p => p.Id)],
            FieldIds = [.. done.SelectMany(p => p.Fields.Select(f => f.Field)).Distinct(StringComparer.Ordinal)],
        };
    }

    private static Task<string?> JournalAsync(ToolInvocation inv, RequirementScope scope, List<PlannedItem> done, CancellationToken ct) =>
        SaveJournalAsync(inv, scope, UpdateFieldsName, [.. done.Select(p => new JournalItem
        {
            Id = p.Id,
            OldValues = p.Fields.ToDictionary(f => f.Field, f => f.Old?.DeepClone(), StringComparer.Ordinal),
            NewValues = p.Fields.ToDictionary(f => f.Field, f => f.New?.DeepClone(), StringComparer.Ordinal),
        })], ct);

    /// <summary>Saves the undo data of a job with the state right after it; null when no journal is set up or it fails.</summary>
    internal static async Task<string?> SaveJournalAsync(ToolInvocation inv, RequirementScope scope, string tool, List<JournalItem> items, CancellationToken ct)
    {
        if (inv.Journal is null || items.Count == 0)
        {
            return null;
        }

        // The state right after the job: undo skips items that changed since.
        Dictionary<string, JsonElement> after = [];
        try
        {
            after = (await WorkItemReader.ReadAsync(scope.Client, scope.ProjectId, [.. items.Select(i => i.Id)], null, ["updated"], scope.BulkRead, ct).ConfigureAwait(false)).Found;
        }
        catch (PolarionException)
        {
            // Without it, undo refuses these items ("state after the job unknown").
        }

        foreach (var item in items)
        {
            item.UpdatedAfter = after.TryGetValue(item.Id, out var a) ? WorkItemReader.FieldValue(a, "updated")?.ToString() : null;
        }

        var entry = new JournalEntry
        {
            JobId = inv.Journal.NewJobId(),
            Tool = tool,
            Time = inv.Time.GetUtcNow(),
            Client = inv.ClientName,
            ConnectionId = scope.Project.Connection.Id,
            Connection = scope.Project.Connection.ShortName,
            Project = scope.ProjectId,
            Items = items,
        };
        try
        {
            inv.Journal.Save(entry);
            return entry.JobId;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or PlatformNotSupportedException)
        {
            Console.Error.WriteLine($"Undo data not writable: {ex.Message}");
            return null;
        }
    }

    // ------------------------------------------------------------------ values

    /// <summary>The attribute value as Polarion sent it (raw JSON), null when empty or missing.</summary>
    public static JsonNode? RawAttribute(JsonElement item, string field) =>
        item.TryGetProperty("attributes", out var attrs) && attrs.ValueKind == JsonValueKind.Object
        && attrs.TryGetProperty(field, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            ? JsonNode.Parse(v.GetRawText())
            : null;

    /// <summary>A raw attribute value as text: rich text as plain text, others as they are.</summary>
    public static string? DisplayText(JsonNode? raw)
    {
        if (raw is null)
        {
            return null;
        }

        using var doc = JsonDocument.Parse(raw.ToJsonString());
        return WorkItemReader.Convert(doc.RootElement) switch
        {
            null => null,
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            var other => other.ToJsonString(Json.Compact),
        };
    }

    internal static async Task<JsonNode?> ToPolarionAsync(RequirementScope scope, FieldInfo info, string type, string id, JsonElement value,
        Dictionary<(string, string), IReadOnlyList<NamedValue>?> options, CancellationToken ct)
    {
        string Where() => $"{id}, field “{info.Id}” ({info.DataType})";
        if (value.ValueKind == JsonValueKind.Null)
        {
            if (info.Required == "yes")
            {
                throw new ToolArgumentException($"{Where()}: the field is required and cannot be emptied.");
            }

            return null;
        }

        var dataType = info.DataType.ToLowerInvariant();
        switch (dataType)
        {
            case "boolean":
                return value.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? JsonValue.Create(value.GetBoolean())
                    : throw new ToolArgumentException($"{Where()}: true or false expected.");
            case "integer":
                return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var l)
                    ? JsonValue.Create(l)
                    : throw new ToolArgumentException($"{Where()}: a whole number expected.");
            case "float":
                return value.ValueKind == JsonValueKind.Number
                    ? JsonValue.Create(value.GetDouble())
                    : throw new ToolArgumentException($"{Where()}: a number expected.");
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new ToolArgumentException($"{Where()}: a text value expected.");
        }

        var s = value.GetString() ?? "";
        switch (dataType)
        {
            case "text/html":
                return new JsonObject { ["type"] = "text/html", ["value"] = HtmlText.FromText(s) };
            case "text" or "text/plain":
                return new JsonObject { ["type"] = "text/plain", ["value"] = s };
            case "date":
                return DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                    ? JsonValue.Create(s)
                    : throw new ToolArgumentException($"{Where()}: a date yyyy-mm-dd expected.");
            case "datetime":
                return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                    ? JsonValue.Create(dt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture))
                    : throw new ToolArgumentException($"{Where()}: a date and time (ISO 8601) expected.");
            case "enum":
                var allowed = await OptionsAsync(scope, info.Id, type, options, ct).ConfigureAwait(false);
                if (allowed is { Count: > 0 } && !allowed.Any(o => string.Equals(o.Id, s, StringComparison.Ordinal)))
                {
                    var byName = allowed.FirstOrDefault(o => string.Equals(o.Name, s, StringComparison.OrdinalIgnoreCase));
                    throw new ToolArgumentException(byName is not null
                        ? $"{Where()}: use the value ID “{byName.Id}”, not the name “{s}”."
                        : $"{Where()}: “{s}” is not allowed. Allowed: {string.Join(", ", allowed.Select(o => o.Id))}");
                }

                return JsonValue.Create(s);
            default:
                return JsonValue.Create(s);
        }
    }

    private static async Task<IReadOnlyList<NamedValue>?> OptionsAsync(RequirementScope scope, string field, string type,
        Dictionary<(string, string), IReadOnlyList<NamedValue>?> cache, CancellationToken ct)
    {
        if (!cache.TryGetValue((field, type), out var values))
        {
            values = await FieldCatalog.OptionsAsync(scope.Client, scope.ProjectId, field, type, ct).ConfigureAwait(false);
            cache[(field, type)] = values;
        }

        return values;
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>"updated" as read and as now: equal when they name the same instant.</summary>
    public static bool SameTime(string? a, string? b)
    {
        if (a is null || b is null)
        {
            return a == b;
        }

        return DateTimeOffset.TryParse(a, CultureInfo.InvariantCulture, DateTimeStyles.None, out var x)
            && DateTimeOffset.TryParse(b, CultureInfo.InvariantCulture, DateTimeStyles.None, out var y)
                ? x == y
                : string.Equals(a, b, StringComparison.Ordinal);
    }

    /// <summary>Same project and same changes → same ID; no state is kept between the calls.</summary>
    internal static string PreviewId(string project, IEnumerable<RequestedChange> changes)
    {
        var sb = new StringBuilder(project).Append('\n');
        foreach (var c in changes.OrderBy(c => c.Id, StringComparer.Ordinal))
        {
            sb.Append(c.Id).Append('|').Append(c.Updated).Append('\n');
            foreach (var (field, value) in c.Fields.OrderBy(f => f.Field, StringComparer.Ordinal))
            {
                sb.Append(field).Append('=').Append(value.GetRawText()).Append('\n');
            }
        }

        return "p-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }

    internal static string? Cut(string? value) => value is { Length: > MaxShownValue } ? value[..MaxShownValue] + "…" : value;

    internal static string Plural(int n, string noun) => $"{n} {noun}{(n == 1 ? "" : "s")}";

    internal static string Serialize(object value) => JsonSerializer.Serialize(value, Json.Compact);
}
