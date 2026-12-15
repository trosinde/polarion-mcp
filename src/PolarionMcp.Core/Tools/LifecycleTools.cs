using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Ipc;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Core.Tools;

/// <summary>
/// Phase 2: <c>polarion_create_requirements</c> and <c>polarion_delete_requirements</c>. Same guardrails as
/// <see cref="WriteTools"/>: write switch, preview for more than one item, approval, per-item result. A created
/// requirement can be undone (undo deletes it); a deleted one cannot, so the approval says so.
/// </summary>
public static class LifecycleTools
{
    public const string CreateName = "polarion_create_requirements";
    public const string DeleteName = "polarion_delete_requirements";

    public static bool CreateChangesData(ToolArgs args) => !(args.Bool("dryRun") ?? Count(args, "requirements") > 1);

    public static bool DeleteChangesData(ToolArgs args) => !(args.Bool("dryRun") ?? Count(args, "items") > 1);

    public static string DescribeCreate(ToolArgs args) => $"create {WriteTools.Plural(Count(args, "requirements"), "requirement")}";

    public static string DescribeDelete(ToolArgs args) => $"DELETE {WriteTools.Plural(Count(args, "items"), "requirement")}";

    private static int Count(ToolArgs args, string name) =>
        args.Raw(name) is { ValueKind: JsonValueKind.Array } a ? a.GetArrayLength() : 0;

    // ------------------------------------------------------------------ create

    internal sealed record NewRequirement(string Type, IReadOnlyList<(string Field, JsonElement Value)> Fields);

    internal static List<NewRequirement> ParseNew(ToolArgs args, int limit)
    {
        if (args.Raw("requirements") is not { ValueKind: JsonValueKind.Array } array || array.GetArrayLength() == 0)
        {
            throw new ToolArgumentException("Parameter “requirements” is missing: a list of {type, fields}.");
        }

        if (array.GetArrayLength() > limit)
        {
            throw new ToolArgumentException($"At most {limit} requirements per call (settings.json writeLimit); got {array.GetArrayLength()}. Split the job.");
        }

        var result = new List<NewRequirement>();
        var n = 0;
        foreach (var e in array.EnumerateArray())
        {
            n++;
            if (e.ValueKind != JsonValueKind.Object)
            {
                throw new ToolArgumentException("Each entry of “requirements” must be an object {type, fields}.");
            }

            var type = e.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String && t.GetString()!.Trim() is { Length: > 0 } ts
                ? ts
                : throw new ToolArgumentException($"Requirement {n} has no “type”.");
            if (!e.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Object || !fields.EnumerateObject().Any())
            {
                throw new ToolArgumentException($"Requirement {n}: “fields” is missing or empty: an object field ID → value (at least “title”).");
            }

            result.Add(new NewRequirement(type, [.. fields.EnumerateObject().Select(p => (p.Name, p.Value.Clone()))]));
        }

        return result;
    }

    private sealed record PlannedNew(int Number, string Type, List<(string Field, string DataType, JsonNode? Value, string? Text)> Fields);

    public static async Task<ToolOutput> CreateAsync(ToolInvocation inv)
    {
        var scope = RequirementScope.Require(inv);
        var ct = scope.Ct;
        var requested = ParseNew(inv.Args, inv.WriteLimit);
        var dryRun = inv.Args.Bool("dryRun") ?? requested.Count > 1;
        var previewId = inv.Args.String("previewId");

        var catalog = await FieldCatalog.ReadForValidationAsync(scope.Client, scope.Project.Connection, scope.ProjectId, scope.Types, ct).ConfigureAwait(false);
        var byId = catalog.Fields.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var writable = catalog.Fields.Where(WriteTools.IsWritable).Select(f => f.Id).Order(StringComparer.Ordinal).ToList();
        var options = new Dictionary<(string, string), IReadOnlyList<NamedValue>?>();
        var planned = new List<PlannedNew>();
        var n = 0;
        foreach (var req in requested)
        {
            n++;
            if (!scope.Types.Contains(req.Type, StringComparer.Ordinal))
            {
                throw new ToolArgumentException($"Requirement {n}: “{req.Type}” is not a requirement type of {scope.ProjectId}. Requirement types: {string.Join(", ", scope.Types)}");
            }

            if (!req.Fields.Any(f => f.Field == "title"))
            {
                throw new ToolArgumentException($"Requirement {n}: “title” is missing.");
            }

            var fields = new List<(string, string, JsonNode?, string?)>();
            foreach (var (field, value) in req.Fields)
            {
                if (!byId.TryGetValue(field, out var info))
                {
                    throw new ToolArgumentException($"Unknown field “{field}” in {scope.ProjectId}. Writable fields: {string.Join(", ", writable)}");
                }

                if (!WriteTools.IsWritable(info))
                {
                    throw new ToolArgumentException($"Field “{field}” ({info.DataType}) cannot be written. Writable fields: {string.Join(", ", writable)}");
                }

                var node = await WriteTools.ToPolarionAsync(scope, info, req.Type, $"requirement {n}", value, options, ct).ConfigureAwait(false);
                if (node is not null)
                {
                    fields.Add((field, info.DataType, node, WriteTools.DisplayText(node)));
                }
            }

            var missing = catalog.Fields.Where(f => f.Required == "yes" && WriteTools.IsWritable(f) && !fields.Any(x => x.Item1 == f.Id)).Select(f => f.Id).ToList();
            if (missing.Count > 0)
            {
                throw new ToolArgumentException($"Requirement {n}: required field(s) missing: {string.Join(", ", missing)}");
            }

            planned.Add(new PlannedNew(n, req.Type, fields));
        }

        var expected = NewPreviewId(scope.ProjectId, requested);
        if (dryRun)
        {
            var preview = new
            {
                summary = $"Preview, nothing created: {WriteTools.Plural(planned.Count, "requirement")} would be created. To apply, call again with the same requirements, dryRun false and previewId.",
                previewId = expected,
                requirements = planned.Select(p => new
                {
                    number = p.Number,
                    type = p.Type,
                    fields = p.Fields.ToDictionary(f => f.Field, f => WriteTools.Cut(f.Text)),
                }).ToList(),
            };
            return new ToolOutput(WriteTools.Serialize(preview), planned.Count) { Result = $"preview {planned.Count}" };
        }

        if (requested.Count > 1 && !string.Equals(previewId, expected, StringComparison.Ordinal))
        {
            throw new ToolArgumentException(previewId is null
                ? "Several requirements: run with dryRun true first and pass the previewId of that answer."
                : "previewId does not match these requirements – run dryRun again with exactly the requirements you want to create.");
        }

        await inv.ConfirmAsync(
            $"create {WriteTools.Plural(planned.Count, "requirement")}",
            [.. planned.SelectMany(p => p.Fields.Select(f => ApprovalChange.Of($"new {p.Type} #{p.Number}", f.Field, null, f.Text)))]).ConfigureAwait(false);

        var writer = new PolarionWriter(scope.Client, scope.Invocation.RightOutcome);
        var created = new List<(string Id, PlannedNew Plan)>();
        var failed = new List<object>();
        string? stop = null;
        foreach (var p in planned)
        {
            if (stop is not null)
            {
                failed.Add(new { number = p.Number, error = "not attempted: " + stop });
                continue;
            }

            try
            {
                var attrs = new JsonObject { ["type"] = p.Type };
                foreach (var f in p.Fields)
                {
                    attrs[f.Field] = f.Value?.DeepClone();
                }

                created.Add((await writer.CreateWorkItemAsync(scope.ProjectId, attrs, ct).ConfigureAwait(false), p));
            }
            catch (PolarionException ex) when (!ex.IsUnauthorized)
            {
                failed.Add(new { number = p.Number, error = ex.Message });
                if (ex.Status == HttpStatusCode.Forbidden)
                {
                    stop = ex.Message;
                }
            }
        }

        var jobId = created.Count > 0
            ? await WriteTools.SaveJournalAsync(inv, scope, CreateName, [.. created.Select(c => new JournalItem
            {
                Id = c.Id,
                Created = true,
                NewValues = c.Plan.Fields.ToDictionary(f => f.Field, f => f.Value?.DeepClone(), StringComparer.Ordinal),
            })], ct).ConfigureAwait(false)
            : null;
        var result = new
        {
            summary = $"{created.Count} created, {failed.Count} failed." + (jobId is null ? "" : $" Job {jobId} (can be undone in Polarion MCP Manager)."),
            jobId,
            created = created.Select(c => new { number = c.Plan.Number, id = c.Id }).ToList(),
            failed,
        };
        return new ToolOutput(WriteTools.Serialize(result), created.Count)
        {
            Result = failed.Count == 0 ? $"OK: {created.Count} created" : $"{created.Count} created, {failed.Count} failed",
            JobId = jobId,
            ItemIds = [.. created.Select(c => c.Id)],
            FieldIds = [.. created.SelectMany(c => c.Plan.Fields.Select(f => f.Field)).Distinct(StringComparer.Ordinal)],
        };
    }

    private static string NewPreviewId(string project, IEnumerable<NewRequirement> requirements)
    {
        var sb = new StringBuilder("create\n").Append(project).Append('\n');
        foreach (var r in requirements)
        {
            sb.Append(r.Type).Append('\n');
            foreach (var (field, value) in r.Fields.OrderBy(f => f.Field, StringComparer.Ordinal))
            {
                sb.Append(field).Append('=').Append(value.GetRawText()).Append('\n');
            }
        }

        return "p-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }

    // ------------------------------------------------------------------ delete

    internal sealed record Doomed(string Id, string Updated);

    internal static List<Doomed> ParseDoomed(ToolArgs args, int limit)
    {
        if (args.Raw("items") is not { ValueKind: JsonValueKind.Array } array || array.GetArrayLength() == 0)
        {
            throw new ToolArgumentException("Parameter “items” is missing: a list of {id, updated}.");
        }

        if (array.GetArrayLength() > limit)
        {
            throw new ToolArgumentException($"At most {limit} requirements per call (settings.json writeLimit); got {array.GetArrayLength()}. Split the job.");
        }

        var result = new List<Doomed>();
        foreach (var e in array.EnumerateArray())
        {
            string Text(string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()!.Trim() is { Length: > 0 } s
                ? s
                : throw new ToolArgumentException($"An entry of “items” has no “{name}” – each entry is {{id, updated}}.");

            var id = WorkItemReader.ShortId(Text("id"));
            if (result.Any(r => r.Id == id))
            {
                throw new ToolArgumentException($"{id} appears twice in “items”.");
            }

            result.Add(new Doomed(id, Text("updated")));
        }

        return result;
    }

    public static async Task<ToolOutput> DeleteAsync(ToolInvocation inv)
    {
        var scope = RequirementScope.Require(inv);
        var ct = scope.Ct;
        var items = ParseDoomed(inv.Args, inv.WriteLimit);
        var dryRun = inv.Args.Bool("dryRun") ?? items.Count > 1;
        var previewId = inv.Args.String("previewId");

        var read = await WorkItemReader.ReadAsync(scope.Client, scope.ProjectId, [.. items.Select(i => i.Id)], scope.Types,
            ["title", "updated", "type"], scope.BulkRead, ct).ConfigureAwait(false);
        var planned = new List<(string Id, string? Title)>();
        var skipped = new List<object>();
        var failed = new List<object>();
        foreach (var item in items)
        {
            if (read.NotFound.Contains(item.Id))
            {
                failed.Add(new { id = item.Id, error = "not found" });
            }
            else if (read.NotRequirement.Contains(item.Id))
            {
                failed.Add(new { id = item.Id, error = "not a requirement" });
            }
            else
            {
                var current = read.Found[item.Id];
                var now = WorkItemReader.FieldValue(current, "updated")?.ToString();
                if (WriteTools.SameTime(now, item.Updated))
                {
                    planned.Add((item.Id, WriteTools.DisplayText(WriteTools.RawAttribute(current, "title"))));
                }
                else
                {
                    skipped.Add(new { id = item.Id, reason = $"changed since you read it (updated {now}) – read it again" });
                }
            }
        }

        var expected = "p-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            "delete\n" + scope.ProjectId + "\n" + string.Join('\n', items.OrderBy(i => i.Id, StringComparer.Ordinal).Select(i => $"{i.Id}|{i.Updated}")))))[..16];
        if (dryRun)
        {
            var preview = new
            {
                summary = $"Preview, nothing deleted: {WriteTools.Plural(planned.Count, "requirement")} would be deleted for good (no undo), {skipped.Count} skipped, {failed.Count} failed. To apply, call again with the same items, dryRun false and previewId.",
                previewId = planned.Count > 0 ? expected : null,
                deletes = planned.Select(p => new { id = p.Id, title = WriteTools.Cut(p.Title) }).ToList(),
                skipped,
                failed,
            };
            return new ToolOutput(WriteTools.Serialize(preview), planned.Count) { Result = $"preview {planned.Count}", ItemIds = [.. planned.Select(p => p.Id)] };
        }

        if (planned.Count == 0)
        {
            var nothing = new { summary = $"Nothing deleted: {skipped.Count} skipped, {failed.Count} failed.", skipped, failed };
            return new ToolOutput(WriteTools.Serialize(nothing), 0) { Result = "nothing to delete" };
        }

        if (items.Count > 1 && !string.Equals(previewId, expected, StringComparison.Ordinal))
        {
            throw new ToolArgumentException(previewId is null
                ? "Several requirements: run with dryRun true first and pass the previewId of that answer."
                : "previewId does not match these items – run dryRun again with exactly the items you want to delete.");
        }

        await inv.ConfirmAsync(
            $"DELETE {WriteTools.Plural(planned.Count, "requirement")} for good – cannot be undone",
            [.. planned.Select(p => ApprovalChange.Of(p.Id, "delete requirement", p.Title, null))]).ConfigureAwait(false);

        var writer = new PolarionWriter(scope.Client, scope.Invocation.RightOutcome);
        var deleted = new List<string>();
        string? stop = null;
        foreach (var (id, _) in planned)
        {
            if (stop is not null)
            {
                skipped.Add(new { id, reason = "not attempted: " + stop });
                continue;
            }

            try
            {
                await writer.DeleteWorkItemAsync(scope.ProjectId, id, ct).ConfigureAwait(false);
                deleted.Add(id);
            }
            catch (PolarionException ex) when (!ex.IsUnauthorized)
            {
                failed.Add(new { id, error = ex.Message });
                if (ex.Status == HttpStatusCode.Forbidden)
                {
                    stop = ex.Message;
                }
            }
        }

        var result = new
        {
            summary = $"{deleted.Count} deleted, {skipped.Count} skipped, {failed.Count} failed. Deleting cannot be undone.",
            deleted,
            skipped,
            failed,
        };
        return new ToolOutput(WriteTools.Serialize(result), deleted.Count)
        {
            Result = failed.Count == 0 ? $"OK: {deleted.Count} deleted" : $"{deleted.Count} deleted, {failed.Count} failed",
            ItemIds = deleted,
        };
    }
}
