using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Server;

/// <summary>
/// <c>polarion-mcp project types &lt;CONN/PROJECT&gt; [--set a,b | --auto]</c> (spec requirement-types,
/// "Project types command"): shows types, link roles and the requirement mapping, or changes the mapping.
/// </summary>
internal sealed class ProjectCommand(ConnectionStore store, IPolarionClientFactory clients, TextWriter output, TextWriter error, TimeProvider? time = null)
{
    public const string Usage = """
        Usage:  polarion-mcp project types <connection>/<project>
                polarion-mcp project types <connection>/<project> --set <type>,<type>
                polarion-mcp project types <connection>/<project> --auto

        Shows the work item types, link roles and requirement types of a project. --set marks the
        given types as requirement types (manual); --auto returns to the automatic mapping.
        """;

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (args.ElementAtOrDefault(0) != "types" || args.ElementAtOrDefault(1) is not { } target || target.StartsWith("--", StringComparison.Ordinal))
        {
            error.WriteLine(Usage);
            return 2;
        }

        var setIndex = Array.FindIndex(args, a => a == "--set");
        var auto = args.Contains("--auto");
        if ((setIndex >= 0 && (auto || setIndex + 1 >= args.Length)) || args.Length > (setIndex >= 0 ? 4 : auto ? 3 : 2))
        {
            error.WriteLine(Usage);
            return 2;
        }

        try
        {
            var (connection, project) = Resolve(target);
            if (project.WorkItemTypes is null)
            {
                await new TypeDetector(store, clients, time).RefreshAsync(connection.ShortName, full: true, ct, project.Id);
                (connection, project) = Resolve(target);
            }

            if (setIndex >= 0)
            {
                if (project.WorkItemTypes is not { } known)
                {
                    error.WriteLine($"Work item types of {project.Id} are not detected yet – run: polarion-mcp connection test {connection.ShortName}");
                    return 1;
                }

                var wanted = args[setIndex + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToList();
                if (wanted.Count == 0)
                {
                    error.WriteLine(Usage);
                    return 2;
                }

                if (wanted.FirstOrDefault(w => !known.Any(k => k.Id == w)) is { } unknown)
                {
                    error.WriteLine($"Unknown type “{unknown}” in {project.Id}. Types: {string.Join(", ", known.Select(k => k.Id))}");
                    return 1;
                }

                Save(connection, project, p =>
                {
                    p.RequirementTypes = wanted;
                    p.RequirementTypesSource = MappingSource.Manual;
                });
            }
            else if (auto)
            {
                Save(connection, project, p =>
                {
                    p.RequirementTypesSource = MappingSource.Auto;
                    p.RequirementTypes = p.WorkItemTypes is { } types ? RequirementMapping.Propose(types) : null;
                });
            }

            Show(Resolve(target));
            return 0;
        }
        catch (ConfigurationException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private (Connection Connection, ProjectSettings Project) Resolve(string target)
    {
        var slash = target.IndexOf('/', StringComparison.Ordinal);
        if (slash < 0)
        {
            var matches = store.Connections.SelectMany(c => c.FindProject(target) is { } p ? [(c, p)] : Array.Empty<(Connection, ProjectSettings)>()).ToList();
            return matches.Count switch
            {
                1 => matches[0],
                0 => throw new ConfigurationException($"Unknown project “{target}”"),
                _ => throw new ConfigurationException($"Project “{target}” exists in several connections – write it as <connection>/{target}"),
            };
        }

        var connection = store.Find(target[..slash]) ?? throw new ConfigurationException($"Unknown connection “{target[..slash]}”");
        var project = connection.FindProject(target[(slash + 1)..]) ?? throw new ConfigurationException($"Unknown project “{target[(slash + 1)..]}” in {connection.ShortName}");
        return (connection, project);
    }

    private void Save(Connection connection, ProjectSettings project, Action<ProjectSettings> change) =>
        store.Update(doc => change(ConnectionStore.Require(doc, connection.ShortName).FindProject(project.Id)
            ?? throw new ConfigurationException($"Unknown project “{project.Id}” in {connection.ShortName}")));

    private void Show((Connection Connection, ProjectSettings Project) target)
    {
        var (c, p) = target;
        output.WriteLine($"{p.Id} = {p.Name} ({c.ShortName})");
        output.WriteLine($"Work item types    {List(p.WorkItemTypes)}");
        output.WriteLine($"Link roles         {List(p.LinkRoles)}");
        var mapping = p.RequirementTypes is { Count: > 0 } rt ? string.Join(", ", rt) : "none";
        output.WriteLine($"Requirement types  {mapping} ({(p.RequirementTypesSource == MappingSource.Manual ? "manual" : "automatic")})");
        if (p.TypesDetectedAt is { } at)
        {
            output.WriteLine($"Detected           {at.ToLocalTime():yyyy-MM-dd HH:mm}");
        }
    }

    private static string List(List<NamedValue>? values) => values switch
    {
        null => "not detected",
        [] => "none",
        _ => string.Join(", ", values.Select(v => v.Name == v.Id ? v.Id : $"{v.Id} ({v.Name})")),
    };
}
