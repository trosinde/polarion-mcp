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
/// All phase 1 tools with group, feature and write flag. polarion_get_history has no handler: it
/// waits until the Polarion REST API offers a history (concept, path C).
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
            "Lists the documents (LiveDocs) of a project with space, document ID and title.",
            ctx => Object(Project(ctx), Cursor()),
            RequirementTools.ListDocumentsAsync, RequiredFeature: Feature.DocumentList, Describe: _ => "list the documents"),
        new("polarion_list_fields", ToolGroup.ReadStructure,
            "Lists the fields of a requirement type: ID, name, data type, standard or custom, allowed values, required. " +
            "Also returns the project's requirement types and link roles. Call it once per project before choosing fields.",
            ctx => Object(Project(ctx), Type(ctx, "Requirement type; default: the project's first requirement type.")),
            RequirementTools.ListFieldsAsync, RequiredFeature: Feature.FieldList, Describe: _ => "read the field list"),
        new("polarion_list_requirement_ids", ToolGroup.ReadRequirements,
            "Returns only requirement IDs plus the total, page by page (first step of reading in stages). " +
            "Pass nextCursor to get the next page; the pages are no snapshot, items may move when requirements change.",
            ListIdsSchema,
            RequirementTools.ListRequirementIdsAsync, Describe: _ => "list requirement IDs"),
        new("polarion_get_requirements", ToolGroup.ReadRequirements,
            "Reads up to 200 requirements per call with exactly the chosen fields (field IDs from polarion_list_fields). " +
            "Default fields: title, type, status, updated; [\"all\"] returns every field incl. description. Rich text comes as plain text. " +
            "IDs that did not fit the response budget come back in remainingIds.",
            ctx => Object(Project(ctx), Ids(), ("fields", StringArray("Field IDs to return, or [\"all\"]."), false)),
            RequirementTools.GetRequirementsAsync, Describe: a => Count(a) is > 0 and var n ? $"read {n} requirements" : "read requirements"),
        new("polarion_get_links", ToolGroup.ReadRequirements,
            "Returns per requirement the linked work items with link role, direction (out/in), ID, type and title. " +
            "Links to projects without read access are left out and named in notes.",
            ctx => Object(Project(ctx), Ids(),
                ("roles", StringArray(ctx.LinkRoles is null ? "Only these link roles (see polarion_list_fields)." : "Only these link roles.", ctx.LinkRoles), false),
                ("direction", String("out, in or both (default).", ["out", "in", "both"]), false)),
            RequirementTools.GetLinksAsync, RequiredFeature: Feature.Links, Describe: a => Count(a) is > 0 and var n ? $"read the links of {n} requirements" : "read links"),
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

    private static (string, System.Text.Json.Nodes.JsonObject, bool) Cursor() =>
        ("cursor", String("nextCursor of the previous answer; omit for the first page."), false);

    private static (string, System.Text.Json.Nodes.JsonObject, bool) Ids() =>
        ("ids", StringArray("Requirement IDs, at most 200 (from polarion_list_requirement_ids).", maxItems: RequirementTools.MaxIds), true);

    private static (string, System.Text.Json.Nodes.JsonObject, bool) Type(SchemaContext ctx, string description) =>
        ("type", String(ctx.RequirementTypes is null ? description + " See polarion_list_fields for the types." : description, ctx.RequirementTypes), false);

    private static System.Text.Json.Nodes.JsonObject ListIdsSchema(SchemaContext ctx)
    {
        var props = new List<(string, System.Text.Json.Nodes.JsonObject, bool)>
        {
            Project(ctx),
            Type(ctx, "Only this requirement type; default: all requirement types of the project."),
            ("status", StringArray("Only these status IDs."), false),
            ("query", String("Further Polarion query (same syntax as in Polarion), combined with AND."), false),
        };
        if (ctx.Offers(Feature.DocumentList))
        {
            props.Add(("document", String("Only requirements in this document: \"space/documentId\" or \"documentId\" (default space)."), false));
        }

        if (ctx.Offers(Feature.ChangedSince))
        {
            props.Add(("changedSince", String("Only requirements updated on or after this date (YYYY-MM-DD)."), false));
        }

        props.Add(Cursor());
        return Object([.. props]);
    }

    private static int Count(ToolArgs a)
    {
        try
        {
            return a.StringList("ids")?.Count ?? 0;
        }
        catch (ToolArgumentException)
        {
            return 0;
        }
    }
}
