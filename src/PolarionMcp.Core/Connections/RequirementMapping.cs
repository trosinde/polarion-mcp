using System.Text.RegularExpressions;

namespace PolarionMcp.Core.Connections;

/// <summary>Which work item types count as requirements (spec requirement-types, design D1).</summary>
public static partial class RequirementMapping
{
    /// <summary>
    /// A type is a requirement type if its ID or name, split into words at camelCase, "_", "-" and
    /// spaces, has a word "req" or a word starting with "requirement".
    /// </summary>
    public static bool LooksLikeRequirement(NamedValue type) => IsMatch(type.Id) || IsMatch(type.Name);

    public static List<string> Propose(IEnumerable<NamedValue> types) =>
        types.Where(LooksLikeRequirement).Select(t => t.Id).ToList();

    /// <summary>Stores detected types and roles; recomputes the mapping only when it is automatic.</summary>
    public static void ApplyDetected(ProjectSettings project, IReadOnlyList<NamedValue> types, IReadOnlyList<NamedValue>? roles, DateTimeOffset at)
    {
        project.WorkItemTypes = [.. types];
        if (roles is not null)
        {
            project.LinkRoles = [.. roles];
        }

        project.TypesDetectedAt = at;
        if (project.RequirementTypesSource == MappingSource.Auto)
        {
            project.RequirementTypes = Propose(types);
        }
    }

    internal static IEnumerable<string> Words(string text) =>
        WordSplit().Split(CamelBoundary().Replace(text, " ")).Where(w => w.Length > 0).Select(w => w.ToLowerInvariant());

    private static bool IsMatch(string text) =>
        Words(text).Any(w => w == "req" || w.StartsWith("requirement", StringComparison.Ordinal));

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")]
    private static partial Regex CamelBoundary();

    [GeneratedRegex("[\\s_\\-]+")]
    private static partial Regex WordSplit();
}
