using System.Diagnostics;
using System.Net;
using System.Text.Json;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Infrastructure;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Core.Polarion;
using static PolarionMcp.Core.Tools.SchemaBuilder;

namespace PolarionMcp.Core.Tools;

/// <summary>
/// All phase 1 tools with group, feature and write flag (design D6). Only the System tools have a
/// handler in this change; the others follow in add-polarion-tools.
/// </summary>
public static class ToolCatalog
{
    public static IReadOnlyList<ToolDefinition> All { get; } =
    [
        new("polarion_list_projects", ToolGroup.System,
            "Lists the Polarion connections and the projects the AI may use, with read/write rights and token status.",
            _ => Object(), ListProjectsAsync, NeedsProject: false),
        new("polarion_ping", ToolGroup.System,
            "Checks whether the Polarion servers answer and shows interface, version and detected features.",
            ctx => Object(("connection", String("Connection short name; all connections when omitted.", ctx.ConnectionNames), false)),
            PingAsync, NeedsProject: false),

        new("polarion_list_documents", ToolGroup.ReadStructure,
            "Lists the documents (LiveDocs) of a project with ID and name.", ctx => Object(Project(ctx))),
        new("polarion_list_fields", ToolGroup.ReadStructure,
            "Lists the fields of a work item type: ID, name, data type, standard or custom, allowed values, required.",
            ctx => Object(Project(ctx)), RequiredFeature: Feature.FieldList),
        new("polarion_list_requirement_ids", ToolGroup.ReadRequirements,
            "Returns only requirement IDs plus the total count, page by page.", ctx => Object(Project(ctx))),
        new("polarion_get_requirements", ToolGroup.ReadRequirements,
            "Reads the chosen fields of up to 200 requirements per call.", ctx => Object(Project(ctx))),
        new("polarion_get_links", ToolGroup.ReadRequirements,
            "Returns the linked work items per requirement with link type and direction.",
            ctx => Object(Project(ctx)), RequiredFeature: Feature.Links),
        new("polarion_get_history", ToolGroup.ReadHistory,
            "Returns the changes of requirements: time, author, field, old and new value.",
            ctx => Object(Project(ctx)), RequiredFeature: Feature.History),
    ];

    public static ToolDefinition? Find(string name) =>
        All.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));

    private static Task<ToolOutput> ListProjectsAsync(ToolInvocation inv)
    {
        var today = DateOnly.FromDateTime(inv.Time.GetLocalNow().DateTime);
        var connections = inv.Store.Connections.Select(c => new
        {
            connection = c.ShortName,
            token = ExpiryStatus.For(c, today).Text,
            @interface = c.Detection?.Interface ?? "not detected",
            projects = c.Projects.Where(p => p.Visible).OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase).Select(p => new
            {
                id = p.Id,
                name = p.Name,
                read = p.Read.Display(),
                write = p.WriteEnabled ? p.Write.Display() : "off",
            }).ToList(),
        }).ToList();
        var count = connections.Sum(c => c.projects.Count);
        var summary = count == 0 ? "No Polarion project available." : $"{count} project(s) in {connections.Count} connection(s).";
        return Task.FromResult(new ToolOutput(Serialize(new { summary, connections }), count));
    }

    private static async Task<ToolOutput> PingAsync(ToolInvocation inv)
    {
        var wanted = inv.Args.String("connection");
        var targets = inv.Store.Connections
            .Where(c => wanted is null || string.Equals(c.ShortName, wanted, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (wanted is not null && targets.Count == 0)
        {
            throw new ToolArgumentException($"Unknown connection “{wanted}”. Available: {string.Join(", ", inv.Store.Connections.Select(c => c.ShortName))}");
        }

        var results = new List<object>();
        foreach (var c in targets)
        {
            string state;
            double? seconds = null;
            try
            {
                var client = inv.Clients.Create(c, inv.Store.ReadToken(c));
                var sw = Stopwatch.StartNew();
                var r = await client.GetRawAsync("/projects?page%5Bsize%5D=1", inv.CancellationToken).ConfigureAwait(false);
                seconds = Math.Round(sw.Elapsed.TotalSeconds, 2);
                state = r.Status == HttpStatusCode.OK ? "OK" : client.Map(r.Status, r.Body).Message;
            }
            catch (Exception ex) when (ex is PolarionException or SecretUnreadableException)
            {
                state = SecretScrubber.Scrub(ex is SecretUnreadableException ? SecretUnreadableException.ShortText : ex.Message);
            }

            var d = c.Detection;
            results.Add(new
            {
                connection = c.ShortName,
                state,
                seconds,
                @interface = d?.Interface ?? "not detected",
                version = d?.Version ?? "unknown",
                pageSizeLimit = d?.PageSizeLimit,
                features = d is null ? null : Enum.GetValues<Feature>().ToDictionary(f => f.Display(), f => FeatureValue(d, f)),
                detectionError = d?.Error,
            });
        }

        var summary = results.Count == 0 ? "No Polarion connection set up." : $"{results.Count} connection(s) checked.";
        return new ToolOutput(Serialize(new { summary, connections = results }), results.Count);
    }

    private static string FeatureValue(DetectionResult d, Feature f) => f == Feature.History && d[f] == FeatureState.No
        ? "not in REST API · postponed"
        : d[f] switch { FeatureState.Yes => "yes", FeatureState.No => "no", _ => "?" };

    private static string Serialize(object value) => JsonSerializer.Serialize(value, Json.Compact);
}
