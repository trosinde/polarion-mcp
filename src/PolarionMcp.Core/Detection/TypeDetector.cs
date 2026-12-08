using System.Net;
using System.Text.Json;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Core.Detection;

/// <summary>
/// Reads work item types and link roles per offered project (spec requirement-types, design D2) and
/// stores them, together with the automatic requirement mapping, in connections.json.
/// GET calls only; results are saved every <see cref="BatchSize"/> projects.
/// </summary>
public sealed class TypeDetector(ConnectionStore store, IPolarionClientFactory clients, TimeProvider? time = null)
{
    public const int BatchSize = 20;
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(24);
    private const int MaxOptions = 1000;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>
    /// Refreshes the types of the offered projects of one or all connections. <paramref name="full"/>
    /// refreshes every project, otherwise only projects without types or older than 24 h.
    /// Returns the number of projects updated.
    /// </summary>
    public async Task<int> RefreshAsync(string? onlyConnection, bool full, CancellationToken ct, string? onlyProject = null)
    {
        var updated = 0;
        foreach (var c in store.Connections.Where(c => onlyConnection is null || string.Equals(c.ShortName, onlyConnection, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            if (c.Detection is not { RestAvailable: true } || c.Unauthorized is not null)
            {
                continue;
            }

            string token;
            try
            {
                token = store.ReadToken(c);
            }
            catch (SecretUnreadableException)
            {
                continue;
            }

            var now = _time.GetUtcNow();
            var due = c.Projects
                .Where(p => p.IsOffered && (onlyProject is null || string.Equals(p.Id, onlyProject, StringComparison.OrdinalIgnoreCase)) && (full || p.WorkItemTypes is null || p.TypesDetectedAt is null || now - p.TypesDetectedAt >= StaleAfter))
                .Select(p => p.Id)
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var client = clients.Create(c, token);
            foreach (var batch in due.Chunk(BatchSize))
            {
                // The client allows at most 4 parallel requests per connection.
                var results = await Task.WhenAll(batch.Select(id => DetectProjectAsync(client, id, ct))).ConfigureAwait(false);
                if (results.Any(r => r.Unauthorized))
                {
                    return updated;
                }

                var at = _time.GetUtcNow();
                store.Update(doc =>
                {
                    var fresh = doc.Connections.FirstOrDefault(x => x.Id == c.Id);
                    foreach (var r in results.Where(r => r.Types is not null))
                    {
                        if (fresh?.FindProject(r.Project) is { } p)
                        {
                            RequirementMapping.ApplyDetected(p, r.Types!, r.Roles, at);
                        }
                    }
                });
                updated += results.Count(r => r.Types is not null);
            }
        }

        return updated;
    }

    private static async Task<ProjectTypes> DetectProjectAsync(PolarionClient client, string projectId, CancellationToken ct)
    {
        try
        {
            var p = Uri.EscapeDataString(projectId);
            var types = await OptionsAsync(client, $"/projects/{p}/workitems/fields/type/actions/getAvailableOptions", ct).ConfigureAwait(false);
            if (types is null)
            {
                return new ProjectTypes(projectId, null, null, false);
            }

            // Not certain on every instance (design D1); without an answer the roles stay unknown.
            var roles = await OptionsAsync(client, $"/projects/{p}/workitems/fields/linkedWorkItems/actions/getAvailableOptions", ct).ConfigureAwait(false);
            return new ProjectTypes(projectId, types, roles ?? [], false);
        }
        catch (PolarionException ex)
        {
            return new ProjectTypes(projectId, null, null, ex.IsUnauthorized);
        }
    }

    /// <summary>All options of a field; null when the instance does not answer 200.</summary>
    internal static async Task<List<NamedValue>?> OptionsAsync(PolarionClient client, string path, CancellationToken ct)
    {
        var size = Math.Min(client.PageSizeLimit, MaxOptions);
        var first = await client.GetRawAsync($"{path}?page%5Bsize%5D={size}&page%5Bnumber%5D=1", ct).ConfigureAwait(false);
        if (first.Status == HttpStatusCode.Unauthorized)
        {
            throw client.Map(first.Status, first.Body);
        }

        if (first.Status != HttpStatusCode.OK)
        {
            return null;
        }

        var all = Parse(first.Body, out var total);
        for (var page = 2; all.Count < Math.Min(total, MaxOptions) && page <= MaxOptions; page++)
        {
            var next = await client.GetRawAsync($"{path}?page%5Bsize%5D={size}&page%5Bnumber%5D={page}", ct).ConfigureAwait(false);
            if (next.Status != HttpStatusCode.OK)
            {
                break;
            }

            var more = Parse(next.Body, out _);
            if (more.Count == 0)
            {
                break;
            }

            all.AddRange(more);
        }

        return all;
    }

    /// <summary>Options as {id, name} objects in "data" (getAvailableOptions).</summary>
    internal static List<NamedValue> Parse(string body, out int total)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var list = new List<NamedValue>();
        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in data.EnumerateArray())
            {
                var id = CapabilityDetector.Str(e, "id") ?? CapabilityDetector.Attr(e, "id");
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }

                list.Add(new NamedValue(id, CapabilityDetector.Str(e, "name") ?? CapabilityDetector.Attr(e, "name") ?? id));
            }
        }

        total = root.TryGetProperty("meta", out var m) && m.TryGetProperty("totalCount", out var t) && t.TryGetInt32(out var tv) ? tv : list.Count;
        return list;
    }

    private sealed record ProjectTypes(string Project, List<NamedValue>? Types, List<NamedValue>? Roles, bool Unauthorized);
}
