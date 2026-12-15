using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Infrastructure;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Core.Polarion;
using static PolarionMcp.Core.Tools.SchemaBuilder;

namespace PolarionMcp.Core.Tools;

/// <summary>
/// All tools with group, feature and write flag (phase 1 reads, phase 2 writes). <c>polarion_get_history</c> has no handler:
/// it waits for Siemens to offer history in the REST API (concept, path C) and stays unlisted.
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
            "Lists the documents (LiveDocs) of a project with space, document ID and title. Pass space/ID as `document` to polarion_list_requirement_ids.",
            ctx => Object(Project(ctx), Cursor()),
            RequirementTools.ListDocumentsAsync, RequiredFeature: Feature.DocumentList, Describe: _ => "list the documents"),
        new("polarion_list_fields", ToolGroup.ReadStructure,
            "Lists the fields of a requirement type: ID, name, data type, standard or custom, allowed values, required (yes/no/?), plus the project's requirement types and link roles. Names its source: fields metadata or a sample of requirements.",
            ctx => Object(Project(ctx), Type(ctx, "Requirement type; default: the project's first requirement type.")),
            RequirementTools.ListFieldsAsync, RequiredFeature: Feature.FieldList, Describe: _ => "read the field list"),
        new("polarion_list_requirement_ids", ToolGroup.ReadRequirements,
            "Returns only requirement IDs plus the total, page by page: call again with `nextCursor` while `more` is true. Read in stages: IDs first, then polarion_get_requirements for the fields you need. The cursor is not a snapshot: items can move between pages when requirements change.",
            ListIdsSchema, RequirementTools.ListRequirementIdsAsync, Describe: _ => "list requirement IDs"),
        new("polarion_get_requirements", ToolGroup.ReadRequirements,
            "Reads up to 200 requirements per call with exactly the chosen fields (default: title, type, status, updated; `all` = every field). Rich text comes as plain text. IDs that did not fit come back in `remainingIds`: call again with them.",
            ctx => Object(Project(ctx), Ids(), ("fields", StringArray("Field IDs to return (see polarion_list_fields), or [\"all\"]. Default: title, type, status, updated."), false)),
            RequirementTools.GetRequirementsAsync, Describe: a => $"read {Count(a, "requirement")}"),
        new("polarion_get_links", ToolGroup.ReadRequirements,
            "Returns per requirement the linked work items with link role, direction (out/in), ID, type and title. Links to projects without read access are left out and counted in `notes`.",
            ctx => Object(Project(ctx), Ids(), Roles(ctx),
                ("direction", String("out, in or both (default both).", ["out", "in", "both"]), false)),
            RequirementTools.GetLinksAsync, RequiredFeature: Feature.Links, Describe: a => $"read the links of {Count(a, "requirement")}"),
        new(WriteTools.UpdateFieldsName, ToolGroup.WriteRequirements,
            "Changes field values of existing requirements. Pass per requirement its `updated` value from polarion_get_requirements: a requirement changed since is skipped. Several requirements: call with dryRun true first (default for more than one), check the preview, then call again with the same changes, dryRun false and the returned previewId. Field IDs from polarion_list_fields; enum fields take value IDs; rich text (description) takes plain text, blank lines separate paragraphs; null empties a field. The answer lists updated, skipped and failed requirements and a job ID the user can undo.",
            UpdateFieldsSchema, WriteTools.UpdateFieldsAsync, Describe: WriteTools.Describe, ChangesData: WriteTools.ChangesData),
        new(LinkTools.SetLinksName, ToolGroup.WriteRequirements,
            "Adds or removes outgoing links of requirements. Each entry: requirement ID, link role (from polarion_list_fields), target ID (PROJ/ID for another project) and action add (default) or remove. An existing link is not added twice; removing a link that does not exist is skipped. Several links: call with dryRun true first (default for more than one), check the preview, then call again with the same links, dryRun false and the returned previewId. The answer lists changed, skipped and failed links and a job ID the user can undo.",
            SetLinksSchema, LinkTools.SetLinksAsync, RequiredFeature: Feature.Links, Describe: LinkTools.Describe, ChangesData: LinkTools.ChangesData),
        new(LifecycleTools.CreateName, ToolGroup.WriteRequirements,
            "Creates new requirements (standalone work items, not placed in a document). Each entry: requirement `type` and `fields` (at least title; field IDs from polarion_list_fields; enum fields take value IDs; rich text takes plain text). Several requirements: call with dryRun true first (default for more than one), check the preview, then call again with the same requirements, dryRun false and the returned previewId. The answer lists the new IDs and a job ID the user can undo (undo deletes them).",
            CreateSchema, LifecycleTools.CreateAsync, Describe: LifecycleTools.DescribeCreate, ChangesData: LifecycleTools.CreateChangesData),
        new(LifecycleTools.DeleteName, ToolGroup.WriteRequirements,
            "Deletes requirements for good; this cannot be undone. Pass per requirement its `updated` value from polarion_get_requirements: a requirement changed since is skipped. Always call with dryRun true first (default for more than one), check the preview, then call again with the same items, dryRun false and the returned previewId. The user must approve.",
            DeleteSchema, LifecycleTools.DeleteAsync, Describe: LifecycleTools.DescribeDelete, ChangesData: LifecycleTools.DeleteChangesData),
        new("polarion_get_history", ToolGroup.ReadHistory,
            "Returns the changes of requirements: time, author, field, old and new value.",
            ctx => Object(Project(ctx)), RequiredFeature: Feature.History),
    ];

    /// <summary>Above this many values a schema lists no enum (schema size, design D3).</summary>
    public const int MaxEnumValues = 100;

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
                // A token that may not list projects pings its first readable project instead.
                var path = c.Detection?.ProjectListScope == CapabilityDetector.ExplicitProjects
                    && c.Projects.FirstOrDefault(p => p.Read == Right.Yes) is { } readable
                    ? $"/projects/{Uri.EscapeDataString(readable.Id)}"
                    : "/projects?page%5Bsize%5D=1";
                var r = await client.GetRawAsync(path, inv.CancellationToken).ConfigureAwait(false);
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

    private static JsonObject ListIdsSchema(SchemaContext ctx)
    {
        var props = new List<(string, JsonObject, bool)>
        {
            Project(ctx),
            Type(ctx, "Only this requirement type; default: all requirement types of the project."),
            ("status", StringArray("Only these status IDs."), false),
            ("query", String("Polarion query (Lucene syntax), combined with AND."), false),
        };
        if (ctx.ChangedSince)
        {
            var since = String("Only requirements updated on or after this date (yyyy-mm-dd).");
            since["format"] = "date";
            props.Add(("changedSince", since, false));
        }

        if (ctx.DocumentList)
        {
            props.Add(("document", String("Only requirements of this document: space/document ID from polarion_list_documents. The IDs come in document order."), false));
            props.Add(("outline", Boolean("With document: also return the chapter headings as {heading, level} before the IDs they head."), false));
        }

        props.Add(Cursor());
        return Object([.. props]);
    }

    private static JsonObject UpdateFieldsSchema(SchemaContext ctx)
    {
        var fields = new JsonObject
        {
            ["type"] = "object",
            ["description"] = "Field ID → new value (text, number, true/false, value ID of an enum field, yyyy-mm-dd, or null to empty it).",
            ["minProperties"] = 1,
        };
        var change = Object(
            ("id", String("Requirement ID, e.g. PROJ-12."), true),
            ("updated", String("The `updated` value polarion_get_requirements returned for this requirement."), true),
            ("fields", fields, true));
        return Object(
            Project(ctx),
            ("changes", ObjectArray("Requirements to change, each with its new field values.", change), true),
            ("dryRun", Boolean("true: only show what would change (default for more than one requirement)."), false),
            ("previewId", String("previewId of the dryRun answer; needed to apply changes to more than one requirement."), false));
    }

    private static JsonObject CreateSchema(SchemaContext ctx)
    {
        var fields = new JsonObject
        {
            ["type"] = "object",
            ["description"] = "Field ID → value (text, number, true/false, value ID of an enum field, yyyy-mm-dd). `title` is required.",
            ["minProperties"] = 1,
        };
        var req = Object(
            ("type", ctx.Types.Count is > 0 and <= MaxEnumValues ? String("Requirement type.", ctx.Types) : String("Requirement type."), true),
            ("fields", fields, true));
        return Object(
            Project(ctx),
            ("requirements", ObjectArray("Requirements to create.", req), true),
            ("dryRun", Boolean("true: only show what would be created (default for more than one requirement)."), false),
            ("previewId", String("previewId of the dryRun answer; needed to create more than one requirement."), false));
    }

    private static JsonObject DeleteSchema(SchemaContext ctx)
    {
        var item = Object(
            ("id", String("Requirement ID, e.g. PROJ-12."), true),
            ("updated", String("The `updated` value polarion_get_requirements returned for this requirement."), true));
        return Object(
            Project(ctx),
            ("items", ObjectArray("Requirements to delete.", item), true),
            ("dryRun", Boolean("true: only show what would be deleted (default for more than one requirement)."), false),
            ("previewId", String("previewId of the dryRun answer; needed to delete more than one requirement."), false));
    }

    private static JsonObject SetLinksSchema(SchemaContext ctx)
    {
        var link = Object(
            ("id", String("Requirement ID the link starts from, e.g. PROJ-12."), true),
            ("role", ctx.Roles.Count is > 0 and <= MaxEnumValues ? String("Link role ID.", ctx.Roles) : String("Link role ID."), true),
            ("target", String("Linked work item: ID in the same project, or PROJECT/ID."), true),
            ("action", String("add (default) or remove.", ["add", "remove"]), false));
        return Object(
            Project(ctx),
            ("links", ObjectArray("Links to add or remove.", link), true),
            ("dryRun", Boolean("true: only show what would change (default for more than one link)."), false),
            ("previewId", String("previewId of the dryRun answer; needed to change more than one link."), false));
    }

    private static (string, JsonObject, bool) Cursor() =>
        ("cursor", String("`nextCursor` of the previous answer; omit for the first page. Valid only with the same project and filters."), false);

    private static (string, JsonObject, bool) Ids() =>
        ("ids", StringArray($"Requirement IDs, at most {RequirementTools.MaxIds}.", maxItems: RequirementTools.MaxIds), true);

    private static (string, JsonObject, bool) Type(SchemaContext ctx, string description) =>
        ("type", ctx.Types.Count is > 0 and <= MaxEnumValues
            ? String(description, ctx.Types)
            : String(description + (ctx.Types.Count > MaxEnumValues ? " The requirement types per project are listed by polarion_list_fields." : "")), false);

    private static (string, JsonObject, bool) Roles(SchemaContext ctx) =>
        ("roles", ctx.Roles.Count is > 0 and <= MaxEnumValues
            ? StringArray("Only these link roles.", ctx.Roles)
            : StringArray("Only these link roles." + (ctx.Roles.Count > MaxEnumValues ? " The link roles per project are listed by polarion_list_fields." : "")), false);

    private static string Count(ToolArgs args, string noun)
    {
        var n = WorkItemReader.NormalizeIds(args.Strings("ids")).Count;
        return $"{n} {noun}{(n == 1 ? "" : "s")}";
    }

    private static string Serialize(object value) => JsonSerializer.Serialize(value, Json.Compact);
}
