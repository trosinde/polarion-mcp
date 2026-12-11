using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;

namespace PolarionMcp.Server;

/// <summary>
/// <c>polarion-mcp project types &lt;CONNECTION/PROJECT&gt; [--set a,b | --auto]</c> (spec requirement-types,
/// "Project types command"): shows the work item types, link roles and the requirement mapping, sets
/// a manual mapping or returns to the automatic one; <c>project write … on|off</c> sets the write switch. Running servers see the change through their
/// file watcher and send notifications/tools/list_changed.
/// </summary>
internal sealed class ProjectCommand(ConnectionStore store, TextWriter output, TextWriter error)
{
    public const string Usage = """
        Usage:  polarion-mcp project types <connection>/<project>
                polarion-mcp project types <connection>/<project> --set <type>,<type>
                polarion-mcp project types <connection>/<project> --auto
                polarion-mcp project write <connection>/<project> on|off
        """;

    public int Run(string[] args)
    {
        if (args.ElementAtOrDefault(0) == "write")
        {
            return Write(args);
        }

        if (args.ElementAtOrDefault(0) != "types" || args.ElementAtOrDefault(1) is not { } target)
        {
            error.WriteLine(Usage);
            return 2;
        }

        var setIndex = Array.FindIndex(args, a => string.Equals(a, "--set", StringComparison.OrdinalIgnoreCase));
        var auto = args.Any(a => string.Equals(a, "--auto", StringComparison.OrdinalIgnoreCase));
        if ((setIndex >= 0 && (auto || setIndex + 1 >= args.Length)) || args.Length > (setIndex >= 0 ? 4 : auto ? 3 : 2))
        {
            error.WriteLine(Usage);
            return 2;
        }

        try
        {
            var (connection, project) = Resolve(target);
            if (setIndex >= 0)
            {
                Set(connection, project, args[setIndex + 1]);
            }
            else if (auto)
            {
                Update(connection, project, p =>
                {
                    p.RequirementTypesSource = MappingSource.Auto;
                    p.RequirementTypes = RequirementMapping.Auto(p.WorkItemTypes ?? []);
                });
            }

            Show(connection, project);
            return 0;
        }
        catch (ConfigurationException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    /// <summary>The write switch of a project (spec write-fields, "Write switch"): new projects start with it off.</summary>
    private int Write(string[] args)
    {
        var value = args.ElementAtOrDefault(2)?.ToLowerInvariant();
        if (args.Length != 3 || value is not ("on" or "off"))
        {
            error.WriteLine(Usage);
            return 2;
        }

        try
        {
            var (connection, project) = Resolve(args[1]);
            Update(connection, project, p => p.WriteEnabled = value == "on");
            var p = store.Find(connection)!.FindProject(project)!;
            output.WriteLine($"Writing in {connection}/{project}: {(p.WriteEnabled ? "on" : "off")} (token write access: {p.Write.Display()})");
            if (p.WriteEnabled)
            {
                output.WriteLine("Write tools follow their permission (default Ask: every change needs your approval in Polarion MCP Manager).");
            }

            return 0;
        }
        catch (ConfigurationException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private (string Connection, string Project) Resolve(string target)
    {
        var slash = target.IndexOf('/');
        if (slash <= 0 || slash == target.Length - 1)
        {
            throw new ConfigurationException($"Write the project as <connection>/<project>, for example POLARION/PROJ-X");
        }

        var c = store.Find(target[..slash]) ?? throw new ConfigurationException($"Unknown connection “{target[..slash]}”");
        var p = c.FindProject(target[(slash + 1)..]) ?? throw new ConfigurationException(
            $"Unknown project “{target[(slash + 1)..]}” in {c.ShortName}. Projects: {string.Join(", ", c.Projects.Select(x => x.Id))}");
        return (c.ShortName, p.Id);
    }

    private void Set(string connection, string projectId, string list)
    {
        var wanted = list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToList();
        if (wanted.Count == 0)
        {
            throw new ConfigurationException("--set needs at least one type");
        }

        Update(connection, projectId, p =>
        {
            if (p.WorkItemTypes is null)
            {
                throw new ConfigurationException($"The work item types of {p.Id} are not detected yet – run: polarion-mcp connection test {connection}");
            }

            var types = new List<string>();
            foreach (var w in wanted)
            {
                var match = p.WorkItemTypes.FirstOrDefault(t => string.Equals(t.Id, w, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ConfigurationException($"Unknown type “{w}” in {p.Id}. Types: {string.Join(", ", p.WorkItemTypes.Select(t => t.Id))}");
                types.Add(match.Id);
            }

            p.RequirementTypes = types;
            p.RequirementTypesSource = MappingSource.Manual;
        });
    }

    private void Update(string connection, string projectId, Action<ProjectSettings> change) =>
        store.Update(doc => change(ConnectionStore.Require(doc, connection).FindProject(projectId)!));

    private void Show(string connection, string projectId)
    {
        var p = store.Find(connection)!.FindProject(projectId)!;
        output.WriteLine($"Project           {connection}/{p.Id} ({p.Name})");
        output.WriteLine($"Work item types   {(p.WorkItemTypes is null ? "not detected yet" : p.WorkItemTypes.Count == 0 ? "none" : string.Join(", ", p.WorkItemTypes.Select(Format)))}");
        output.WriteLine($"Link roles        {(p.LinkRoles is not { Count: > 0 } roles ? "not reported by the instance" : string.Join(", ", roles.Select(Format)))}");
        var source = p.RequirementTypesSource == MappingSource.Manual ? "manual" : "automatic";
        output.WriteLine($"Requirement types {(p.RequirementTypeIds.Count == 0 ? "none" : string.Join(", ", p.RequirementTypeIds))} ({source})");
        if (p.TypesDetectedAt is { } at)
        {
            output.WriteLine($"Detected          {at.ToLocalTime():yyyy-MM-dd HH:mm}");
        }
    }

    private static string Format(NamedValue v) => v.Name.Length > 0 && v.Name != v.Id ? $"{v.Id} ({v.Name})" : v.Id;
}
