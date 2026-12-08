using System.Net;
using System.Text.Json;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Core.Detection;

/// <summary>
/// Reads the work item types and link roles of each offered project and stores them with the
/// automatic requirement mapping (design D1, D2). GET only. Runs in the background after the start
/// detection (stale projects only) and fully at connection add, test and set-token.
/// </summary>
public sealed class TypeDetector(ConnectionStore store, IPolarionClientFactory clients, TimeProvider? time = null)
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);
    public const int SaveEvery = 20;
    public const int MaxParallel = 4;
    private const int MaxOptions = 1000;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Detects types and roles; returns the number of projects updated.</summary>
    /// <param name="onlyConnection">One connection short name, or all.</param>
    /// <param name="staleOnly">Only projects without types or with types older than 24 h.</param>
    /// <param name="onSaved">Called after each save (the server checks the tool listing).</param>
    public async Task<int> DetectAsync(string? onlyConnection, bool staleOnly, Func<CancellationToken, Task>? onSaved, CancellationToken ct)
    {
        var updated = 0;
        foreach (var c in store.Connections.Where(c => onlyConnection is null || string.Equals(c.ShortName, onlyConnection, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            if (c.Detection is { RestAvailable: false } || c.Unauthorized is not null)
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
            var due = c.Projects.Where(p => p.IsOffered && (!staleOnly || p.WorkItemTypes is null || p.TypesDetectedAt is null || now - p.TypesDetectedAt > MaxAge))
                .Select(p => p.Id).ToList();
            var client = clients.Create(c, token);
            foreach (var batch in due.Chunk(SaveEvery))
            {
                var results = new System.Collections.Concurrent.ConcurrentDictionary<string, (List<NamedValue> Types, List<NamedValue>? Roles)>(StringComparer.OrdinalIgnoreCase);
                await Parallel.ForEachAsync(batch, new ParallelOptions { MaxDegreeOfParallelism = MaxParallel, CancellationToken = ct }, async (projectId, token2) =>
                {
                    if (await DetectProjectAsync(client, projectId, token2).ConfigureAwait(false) is { } r)
                    {
                        results[projectId] = r;
                    }
                }).ConfigureAwait(false);

                if (results.IsEmpty)
                {
                    continue;
                }

                var at = _time.GetUtcNow();
                store.Update(doc =>
                {
                    if (doc.Connections.FirstOrDefault(x => x.Id == c.Id) is not { } fresh)
                    {
                        return;
                    }

                    foreach (var (projectId, (types, roles)) in results)
                    {
                        if (fresh.FindProject(projectId) is { } p)
                        {
                            RequirementMapping.ApplyTypes(p, types, roles, at);
                        }
                    }
                });
                updated += results.Count;
                if (onSaved is not null)
                {
                    await onSaved(ct).ConfigureAwait(false);
                }
            }
        }

        return updated;
    }

    /// <summary>Types and roles of one project; null when the types could not be read (keep the stored ones).</summary>
    public static async Task<(List<NamedValue> Types, List<NamedValue>? Roles)?> DetectProjectAsync(PolarionClient client, string projectId, CancellationToken ct)
    {
        List<NamedValue> types;
        try
        {
            types = Options(await client.GetAllAsync(PolarionPaths.FieldOptions(projectId, "type"), MaxOptions, ct).ConfigureAwait(false));
        }
        catch (PolarionException ex) when (!ex.IsUnauthorized)
        {
            return null;
        }

        List<NamedValue>? roles;
        try
        {
            roles = Options(await client.GetAllAsync(PolarionPaths.FieldOptions(projectId, "linkedWorkItems"), MaxOptions, ct).ConfigureAwait(false));
        }
        catch (PolarionException ex) when (ex.Status is { } status && status is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            or HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable))
        {
            // The instance does not report link roles: no roles, no enum (spec "Link roles not detectable").
            roles = [];
        }
        catch (PolarionException ex) when (!ex.IsUnauthorized)
        {
            roles = null; // busy or no access right now: keep the stored roles
        }

        return (types, roles);
    }

    /// <summary>Options of getAvailableOptions as ID and name.</summary>
    public static List<NamedValue> Options(PolarionPage page) =>
        page.Items.Select(e =>
        {
            var id = CapabilityDetector.Str(e, "id") ?? CapabilityDetector.Attr(e, "id") ?? "";
            var name = CapabilityDetector.Str(e, "name") ?? CapabilityDetector.Attr(e, "name") ?? id;
            return new NamedValue(id, name);
        }).Where(v => v.Id.Length > 0).DistinctBy(v => v.Id).ToList();
}
