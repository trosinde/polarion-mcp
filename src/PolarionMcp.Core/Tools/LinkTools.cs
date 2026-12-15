using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Ipc;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Core.Tools;

/// <summary>
/// Phase 2: <c>polarion_set_links</c> adds and removes outgoing links of requirements (spec write-links).
/// Same guardrails as <see cref="WriteTools"/>: write switch, preview for more than one link, approval with
/// every link, per-link result, undo through the <see cref="WriteJournal"/>.
/// </summary>
public static class LinkTools
{
    public const string SetLinksName = "polarion_set_links";

    /// <summary>A call without dryRun changes data when it holds one link, or dryRun is false.</summary>
    public static bool ChangesData(ToolArgs args) => !(args.Bool("dryRun") ?? CountLinks(args) > 1);

    private static int CountLinks(ToolArgs args) =>
        args.Raw("links") is { ValueKind: JsonValueKind.Array } a ? a.GetArrayLength() : 0;

    public static string Describe(ToolArgs args)
    {
        var n = CountLinks(args);
        return $"change {n} link{(n == 1 ? "" : "s")}";
    }

    internal sealed record RequestedLink(string Id, bool Remove, string Role, string TargetProject, string TargetId)
    {
        public string Key => UndoService.LinkKey(Role, TargetProject, TargetId);

        public string Verb => Remove ? "remove" : "add";
    }

    internal static List<RequestedLink> ParseLinks(ToolArgs args, string project, int limit)
    {
        if (args.Raw("links") is not { ValueKind: JsonValueKind.Array } array || array.GetArrayLength() == 0)
        {
            throw new ToolArgumentException("Parameter “links” is missing: a list of {id, role, target, action}.");
        }

        if (array.GetArrayLength() > limit)
        {
            throw new ToolArgumentException($"At most {limit} links per call (settings.json writeLimit); got {array.GetArrayLength()}. Split the job.");
        }

        var result = new List<RequestedLink>();
        foreach (var e in array.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object)
            {
                throw new ToolArgumentException("Each entry of “links” must be an object {id, role, target, action}.");
            }

            string Text(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()!.Trim() is { Length: > 0 } s
                ? s
                : throw new ToolArgumentException($"An entry of “links” has no “{name}”.");

            var id = WorkItemReader.ShortId(Text("id"));
            var role = Text("role");
            var target = Text("target");
            var slash = target.IndexOf('/', StringComparison.Ordinal);
            var (targetProject, targetId) = slash > 0 ? (target[..slash], target[(slash + 1)..]) : (project, target);
            var action = e.TryGetProperty("action", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString()!.Trim().ToLowerInvariant() : "add";
            if (action is not ("add" or "remove"))
            {
                throw new ToolArgumentException($"{id}: action “{action}” – use add or remove.");
            }

            var link = new RequestedLink(id, action == "remove", role, targetProject, targetId);
            if (result.Any(r => r.Id == link.Id && r.Key == link.Key))
            {
                throw new ToolArgumentException($"{id} → {target} ({role}) appears twice in “links”.");
            }

            result.Add(link);
        }

        return result;
    }

    public static async Task<ToolOutput> SetLinksAsync(ToolInvocation inv)
    {
        var scope = RequirementScope.Require(inv);
        WorkItemReader.RequireFeature(scope.Project, Feature.Links);
        var ct = scope.Ct;
        var links = ParseLinks(inv.Args, scope.ProjectId, inv.WriteLimit);
        var dryRun = inv.Args.Bool("dryRun") ?? links.Count > 1;
        var previewId = inv.Args.String("previewId");

        // Link roles the project knows.
        var roles = scope.Project.Project.LinkRoles ?? [];
        if (roles.Count == 0)
        {
            throw new ToolArgumentException($"The link roles of {scope.ProjectId} are not known – links cannot be changed there.");
        }

        foreach (var role in links.Select(l => l.Role).Distinct(StringComparer.Ordinal))
        {
            if (!roles.Any(r => string.Equals(r.Id, role, StringComparison.Ordinal)))
            {
                throw new ToolArgumentException($"Unknown link role “{role}” in {scope.ProjectId}. Link roles: {string.Join(", ", roles.Select(r => r.Id))}");
            }
        }

        // Target projects: visible and readable in the same connection.
        var targetProjects = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in links.Select(l => l.TargetProject).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var p = scope.Project.Connection.FindProject(name);
            if (p is null || !p.IsOffered)
            {
                throw new ToolArgumentException($"Target project “{name}” is not available in {scope.Project.Connection.ShortName}.");
            }

            targetProjects[name] = p.Id;
        }

        links = [.. links.Select(l => l with { TargetProject = targetProjects[l.TargetProject] })];

        // Sources: requirements of the project, with their outgoing links.
        var sourceIds = links.Select(l => l.Id).Distinct(StringComparer.Ordinal).ToList();
        var read = await WorkItemReader.ReadAsync(scope.Client, scope.ProjectId, sourceIds, scope.Types, ["title", "linkedWorkItems"], scope.BulkRead, ct).ConfigureAwait(false);
        var existing = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var (id, item) in read.Found)
        {
            var outgoing = RequirementTools.OutgoingFromRelationship(item);
            if (outgoing is null)
            {
                var page = await scope.Client.GetAllAsync(PolarionPaths.LinkedWorkItems(scope.ProjectId, id), 10_000, ct).ConfigureAwait(false);
                outgoing = [.. page.Items.Select(l => RequirementTools.ParseLink(l, "out")).OfType<RequirementTools.Link>()];
            }

            existing[id] = new HashSet<string>(outgoing.Select(l => UndoService.LinkKey(l.Role, l.Project, l.Id)), StringComparer.OrdinalIgnoreCase);
        }

        // Targets must exist (any type: a requirement may link to a test case).
        var missingTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in links.Where(l => !l.Remove).GroupBy(l => l.TargetProject, StringComparer.OrdinalIgnoreCase))
        {
            var ids = group.Select(l => l.TargetId).Distinct(StringComparer.Ordinal).ToList();
            var targets = await WorkItemReader.ReadAsync(scope.Client, group.Key, ids, null, ["title"], scope.BulkRead, ct).ConfigureAwait(false);
            foreach (var id in targets.NotFound)
            {
                missingTargets.Add($"{group.Key}/{id}");
            }
        }

        var planned = new List<RequestedLink>();
        var skipped = new List<object>();
        var failed = new List<object>();
        foreach (var l in links)
        {
            var shown = Shown(l, scope.ProjectId);
            if (read.NotFound.Contains(l.Id) || read.NotRequirement.Contains(l.Id))
            {
                failed.Add(new { id = l.Id, link = shown, error = read.NotFound.Contains(l.Id) ? "not found" : "not a requirement" });
            }
            else if (!l.Remove && missingTargets.Contains($"{l.TargetProject}/{l.TargetId}"))
            {
                failed.Add(new { id = l.Id, link = shown, error = "target not found" });
            }
            else if (!l.Remove && l.TargetProject.Equals(scope.ProjectId, StringComparison.OrdinalIgnoreCase) && l.TargetId == l.Id)
            {
                failed.Add(new { id = l.Id, link = shown, error = "a requirement cannot link to itself" });
            }
            else if (existing[l.Id].Contains(l.Key) != l.Remove)
            {
                skipped.Add(new { id = l.Id, link = shown, reason = l.Remove ? "no such link" : "link exists already" });
            }
            else
            {
                planned.Add(l);
            }
        }

        var expectedPreview = PreviewId(scope.ProjectId, links);
        if (dryRun)
        {
            var preview = new
            {
                summary = $"Preview, nothing changed: {WriteTools.Plural(planned.Count, "link")} would change, {skipped.Count} skipped, {failed.Count} failed. To apply, call again with the same links, dryRun false and previewId.",
                previewId = planned.Count > 0 ? expectedPreview : null,
                changes = planned.Select(l => new { id = l.Id, action = l.Verb, link = Shown(l, scope.ProjectId) }).ToList(),
                skipped,
                failed,
            };
            return new ToolOutput(WriteTools.Serialize(preview), planned.Count)
            {
                Result = $"preview {planned.Count}",
                ItemIds = [.. planned.Select(l => l.Id).Distinct(StringComparer.Ordinal)],
                FieldIds = ["linkedWorkItems"],
            };
        }

        if (planned.Count == 0)
        {
            var nothing = new { summary = $"Nothing changed: {skipped.Count} skipped, {failed.Count} failed.", skipped, failed };
            return new ToolOutput(WriteTools.Serialize(nothing), 0) { Result = "nothing to change" };
        }

        if (links.Count > 1 && !string.Equals(previewId, expectedPreview, StringComparison.Ordinal))
        {
            throw new ToolArgumentException(previewId is null
                ? "Several links: run with dryRun true first and pass the previewId of that answer."
                : "previewId does not match these links – run dryRun again with exactly the links you want to change.");
        }

        await inv.ConfirmAsync(
            $"change {WriteTools.Plural(planned.Count, "link")}",
            [.. planned.Select(l => ApprovalChange.Of(l.Id, $"{l.Verb} link {Shown(l, scope.ProjectId)}", null, null))]).ConfigureAwait(false);

        var writer = new PolarionWriter(scope.Client, scope.Invocation.RightOutcome);
        var done = new List<RequestedLink>();
        string? stop = null;
        foreach (var l in planned)
        {
            if (stop is not null)
            {
                skipped.Add(new { id = l.Id, link = Shown(l, scope.ProjectId), reason = "not attempted: " + stop });
                continue;
            }

            try
            {
                if (l.Remove)
                {
                    await writer.DeleteLinkAsync(scope.ProjectId, l.Id, l.Role, l.TargetProject, l.TargetId, ct).ConfigureAwait(false);
                }
                else
                {
                    await writer.CreateLinkAsync(scope.ProjectId, l.Id, l.Role, l.TargetProject, l.TargetId, ct).ConfigureAwait(false);
                }

                done.Add(l);
            }
            catch (PolarionException ex) when (!ex.IsUnauthorized)
            {
                failed.Add(new { id = l.Id, link = Shown(l, scope.ProjectId), error = ex.Message });
                if (ex.Status == HttpStatusCode.Forbidden)
                {
                    stop = ex.Message;
                }
            }
        }

        var journal = done.GroupBy(l => l.Id, StringComparer.Ordinal).Select(g => new JournalItem
        {
            Id = g.Key,
            AddedLinks = [.. g.Where(l => !l.Remove).Select(l => l.Key)],
            RemovedLinks = [.. g.Where(l => l.Remove).Select(l => l.Key)],
        }).ToList();
        var jobId = await WriteTools.SaveJournalAsync(inv, scope, SetLinksName, journal, ct).ConfigureAwait(false);
        var result = new
        {
            summary = $"{WriteTools.Plural(done.Count, "link")} changed, {skipped.Count} skipped, {failed.Count} failed." + (jobId is null ? "" : $" Job {jobId} (can be undone in Polarion MCP Manager)."),
            jobId,
            changed = done.Select(l => new { id = l.Id, action = l.Verb, link = Shown(l, scope.ProjectId) }).ToList(),
            skipped,
            failed,
        };
        return new ToolOutput(WriteTools.Serialize(result), done.Count)
        {
            Result = failed.Count == 0 ? $"OK: {done.Count} links changed" : $"{done.Count} links changed, {failed.Count} failed",
            JobId = jobId,
            ItemIds = [.. done.Select(l => l.Id).Distinct(StringComparer.Ordinal)],
            FieldIds = done.Count > 0 ? ["linkedWorkItems"] : [],
        };
    }

    /// <summary>"XPR-40 (verifies)" in the same project, "LAB/LAB-1 (verifies)" in another one.</summary>
    private static string Shown(RequestedLink l, string project) =>
        (string.Equals(l.TargetProject, project, StringComparison.OrdinalIgnoreCase) ? l.TargetId : $"{l.TargetProject}/{l.TargetId}") + $" ({l.Role})";

    /// <summary>Same project and same links → same ID; no state is kept between the calls.</summary>
    internal static string PreviewId(string project, IEnumerable<RequestedLink> links)
    {
        var sb = new StringBuilder("links\n").Append(project).Append('\n');
        foreach (var l in links.OrderBy(l => l.Id, StringComparer.Ordinal).ThenBy(l => l.Key, StringComparer.Ordinal))
        {
            sb.Append(l.Id).Append('|').Append(l.Verb).Append('|').Append(l.Key).Append('\n');
        }

        return "p-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }
}
