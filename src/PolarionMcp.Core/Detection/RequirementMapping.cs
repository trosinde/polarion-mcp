using System.Text.RegularExpressions;
using PolarionMcp.Core.Connections;

namespace PolarionMcp.Core.Detection;

/// <summary>Automatic mapping of work item types to requirement types (design D1).</summary>
public static partial class RequirementMapping
{
    /// <summary>
    /// A type counts as a requirement type if its ID or name, split into words at camelCase, "_",
    /// "-" and spaces, has a word "req" or a word starting with "requirement".
    /// </summary>
    public static bool IsRequirementType(NamedValue type) => IsRequirementWord(type.Id) || IsRequirementWord(type.Name);

    public static List<string> Auto(IEnumerable<NamedValue> types) =>
        types.Where(IsRequirementType).Select(t => t.Id).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Stores types and roles and recomputes an automatic mapping; a manual one is kept.</summary>
    public static void ApplyTypes(ProjectSettings project, IReadOnlyList<NamedValue> types, IReadOnlyList<NamedValue>? roles, DateTimeOffset at)
    {
        project.WorkItemTypes = [.. types];
        if (roles is not null)
        {
            project.LinkRoles = [.. roles];
        }

        project.TypesDetectedAt = at;
        if (project.RequirementTypesSource != MappingSource.Manual)
        {
            project.RequirementTypes = Auto(types);
            project.RequirementTypesSource = MappingSource.Auto;
        }
    }

    internal static IEnumerable<string> Words(string text) =>
        AcronymSplit().Replace(CamelSplit().Replace(text, "$1 $2"), " ").Split([' ', '_', '-', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(w => w.ToLowerInvariant());

    private static bool IsRequirementWord(string text) =>
        Words(text).Any(w => w == "req" || w.StartsWith("requirement", StringComparison.Ordinal));

    // Between a lower-case letter or digit and an upper-case letter: "sysReq" → "sys Req".
    [GeneratedRegex("([a-z0-9])([A-Z])")]
    private static partial Regex CamelSplit();

    // Before the last upper-case letter of an acronym: "SWReq" → "SW Req".
    [GeneratedRegex("(?<=[A-Z])(?=[A-Z][a-z])")]
    private static partial Regex AcronymSplit();
}
