using System.Net;
using System.Text.Json.Nodes;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Infrastructure;

namespace PolarionMcp.Core.Polarion;

/// <summary>
/// The only code that changes data in Polarion (spec polarion-adapter, "Read-only by construction"). Used by
/// the write tools and by undo; every method sends one request and maps errors like the read side.
/// <paramref name="outcome"/> learns the rights of the project from each answer: accepted or 403.
/// </summary>
public sealed class PolarionWriter(PolarionClient client, Action<string, RightKind, bool>? outcome = null)
{
    public PolarionClient Client => client;

    /// <summary>PATCH of a work item's attributes (Siemens REST: "Update a Work Item").</summary>
    public async Task UpdateWorkItemAsync(string project, string id, JsonObject attributes, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["data"] = new JsonObject
            {
                ["type"] = "workitems",
                ["id"] = $"{project}/{id}",
                ["attributes"] = attributes,
            },
        };
        var r = await client.SendWriteAsync(HttpMethod.Patch, PolarionPaths.WorkItem(project, id), body.ToJsonString(Json.Compact), ct).ConfigureAwait(false);
        Ensure(r, project, RightKind.Write);
    }

    /// <summary>POST of one work item (Siemens REST: "Create Work Items"); returns the new short ID.</summary>
    public async Task<string> CreateWorkItemAsync(string project, JsonObject attributes, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["data"] = new JsonArray(new JsonObject { ["type"] = "workitems", ["attributes"] = attributes }),
        };
        var r = await client.SendWriteAsync(HttpMethod.Post, PolarionPaths.WorkItems(project), body.ToJsonString(Json.Compact), ct).ConfigureAwait(false);
        Ensure(r, project, RightKind.Write);
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(r.Body);
            var id = doc.RootElement.GetProperty("data")[0].GetProperty("id").GetString();
            return id is { Length: > 0 } ? id[(id.LastIndexOf('/') + 1)..] : throw new FormatException();
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentOutOfRangeException)
        {
            throw new PolarionException("Polarion created the work item but did not return its ID.", r.Status);
        }
    }

    /// <summary>DELETE of a work item (Siemens REST: "Delete a Work Item").</summary>
    public async Task DeleteWorkItemAsync(string project, string id, CancellationToken ct)
    {
        // The REST API only deletes through the collection ("Delete Work Items"); the single resource answers 405.
        var body = new JsonObject
        {
            ["data"] = new JsonArray(new JsonObject { ["type"] = "workitems", ["id"] = $"{project}/{id}" }),
        };
        var r = await client.SendWriteAsync(HttpMethod.Delete, PolarionPaths.WorkItems(project), body.ToJsonString(), ct).ConfigureAwait(false);
        Ensure(r, project, RightKind.Write);
    }

    /// <summary>POST of one link from a work item (Siemens REST: "Create Linked Work Items").</summary>
    public async Task CreateLinkAsync(string project, string id, string role, string targetProject, string targetId, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["data"] = new JsonArray(new JsonObject
            {
                ["type"] = "linkedworkitems",
                ["attributes"] = new JsonObject { ["role"] = role, ["suspect"] = false },
                ["relationships"] = new JsonObject
                {
                    ["workItem"] = new JsonObject
                    {
                        ["data"] = new JsonObject { ["type"] = "workitems", ["id"] = $"{targetProject}/{targetId}" },
                    },
                },
            }),
        };
        var r = await client.SendWriteAsync(HttpMethod.Post, PolarionPaths.LinkedWorkItems(project, id), body.ToJsonString(Json.Compact), ct).ConfigureAwait(false);
        Ensure(r, project, RightKind.Links);
    }

    /// <summary>DELETE of one link (Siemens REST: "Delete a Linked Work Item").</summary>
    public async Task DeleteLinkAsync(string project, string id, string role, string targetProject, string targetId, CancellationToken ct)
    {
        var r = await client.SendWriteAsync(HttpMethod.Delete, PolarionPaths.LinkedWorkItem(project, id, role, targetProject, targetId), null, ct).ConfigureAwait(false);
        Ensure(r, project, RightKind.Links);
    }

    private void Ensure(RawResponse r, string project, RightKind kind)
    {
        if ((int)r.Status is >= 200 and < 300)
        {
            outcome?.Invoke(project, kind, true);
            return;
        }

        if (r.Status == HttpStatusCode.Forbidden)
        {
            outcome?.Invoke(project, kind, false);
            throw new PolarionException($"Token has no write access in {project}", r.Status, shortText: "403 No write access");
        }

        throw client.Map(r.Status, r.Body);
    }
}
