namespace PolarionMcp.Core.Polarion;

/// <summary>
/// REST paths below /rest/v1 that are not certain from the Siemens docs. Each comes with candidates
/// or a fallback; the probe confirms them at a real instance (design, "Risks").
/// </summary>
public static class PolarionPaths
{
    public const string DefaultSpace = "_default";

    private static string E(string s) => Uri.EscapeDataString(s);

    public static string WorkItems(string project) => $"/projects/{E(project)}/workitems";

    public static string WorkItem(string project, string id) => $"/projects/{E(project)}/workitems/{E(id)}";

    public static string LinkedWorkItems(string project, string id) => $"{WorkItem(project, id)}/linkedworkitems";

    /// <summary>One link of a work item: role, target project and target ID (Siemens REST: linkedworkitems/{roleId}/{targetProjectId}/{linkedWorkItemId}).</summary>
    public static string LinkedWorkItem(string project, string id, string role, string targetProject, string targetId) =>
        $"{LinkedWorkItems(project, id)}/{E(role)}/{E(targetProject)}/{E(targetId)}";

    /// <summary>getAvailableOptions of a work item field, optionally for one work item type.</summary>
    public static string FieldOptions(string project, string field, string? type = null) =>
        $"/projects/{E(project)}/workitems/fields/{E(field)}/actions/getAvailableOptions" + (type is null ? "" : $"?type={E(type)}");

    /// <summary>Candidates for getFieldsMetadata (Polarion 2512 and later): project-scoped, then global.</summary>
    public static IEnumerable<(string Scope, string Path)> FieldsMetadata(string project, string type)
    {
        yield return ("project", $"/projects/{E(project)}/actions/getFieldsMetadata?resourceType=workitems&targetType={E(type)}");
        yield return ("global", $"/actions/getFieldsMetadata?resourceType=workitems&targetType={E(type)}");
    }

    public static string FieldsMetadata(string scope, string project, string type) =>
        FieldsMetadata(project, type).FirstOrDefault(c => c.Scope == scope).Path ?? FieldsMetadata(project, type).First().Path;

    public static string Documents(string project, string space) => $"/projects/{E(project)}/spaces/{E(space)}/documents";

    public static string DocumentParts(string project, string space, string document) =>
        $"/projects/{E(project)}/spaces/{E(space)}/documents/{E(document)}/parts";

    /// <summary>All documents of a project, across spaces (Siemens specification: getDocuments).</summary>
    public static string ProjectDocuments(string project) => $"/projects/{E(project)}/documents";

    /// <summary>
    /// Candidates for the document list: all documents of the project, or only the default space. The
    /// specification has no endpoint that lists the spaces of a project.
    /// </summary>
    public static IEnumerable<(string Scope, string Path)> DocumentListProbes(string project)
    {
        yield return ("project", ProjectDocuments(project) + "?page%5Bsize%5D=1");
        yield return ("default-space", Documents(project, DefaultSpace) + "?page%5Bsize%5D=1");
    }
}
