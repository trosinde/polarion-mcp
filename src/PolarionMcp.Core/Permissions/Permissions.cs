using System.Text.Json;
using System.Text.Json.Serialization;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Infrastructure;

namespace PolarionMcp.Core.Permissions;

[JsonConverter(typeof(JsonStringEnumConverter<ToolGroup>))]
public enum ToolGroup
{
    System,
    ReadStructure,
    ReadRequirements,
    ReadHistory,
    WriteRequirements,
}

[JsonConverter(typeof(JsonStringEnumConverter<PermissionMode>))]
public enum PermissionMode
{
    Allowed,
    Ask,
    Blocked,
}

public static class ToolGroups
{
    public static bool IsWrite(this ToolGroup g) => g == ToolGroup.WriteRequirements;

    public static string Display(this ToolGroup g) => g switch
    {
        ToolGroup.System => "System",
        ToolGroup.ReadStructure => "Read structure",
        ToolGroup.ReadRequirements => "Read requirements",
        ToolGroup.ReadHistory => "Read history",
        ToolGroup.WriteRequirements => "Write requirements",
        _ => g.ToString(),
    };

    /// <summary>Safe defaults (spec "Groups and safe defaults"): read Allowed, write Ask.</summary>
    public static PermissionMode Default(this ToolGroup g) => g.IsWrite() ? PermissionMode.Ask : PermissionMode.Allowed;

    /// <summary>Blocked &gt; Ask &gt; Allowed.</summary>
    public static PermissionMode MostRestrictive(PermissionMode a, PermissionMode b) => (PermissionMode)Math.Max((int)a, (int)b);
}

/// <summary>Modes of one level (group and/or tool).</summary>
public sealed class LevelModes
{
    public Dictionary<ToolGroup, PermissionMode> Groups { get; set; } = [];

    public Dictionary<string, PermissionMode> Tools { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsEmpty => Groups.Count == 0 && Tools.Count == 0;
}

/// <summary>Content of permissions.json (schema 1).</summary>
public sealed class PermissionSettings
{
    public const int CurrentSchema = 1;

    public int Schema { get; set; } = CurrentSchema;

    /// <summary>Global level: per group and per tool.</summary>
    public LevelModes Global { get; set; } = new();

    /// <summary>Per connection short name.</summary>
    public Dictionary<string, LevelModes> Connections { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per "CONNECTION/PROJECT".</summary>
    public Dictionary<string, LevelModes> Projects { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static string ProjectKey(string connection, string project) => $"{connection}/{project}";
}

/// <summary>Why a call may not run as asked; <see cref="Message"/> is the text for the AI.</summary>
public sealed record EffectiveMode(PermissionMode Mode, string? Message = null)
{
    public static readonly EffectiveMode Allowed = new(PermissionMode.Allowed);
}

/// <summary>Resolves the effective mode of a call (spec tool-permissions).</summary>
public static class PermissionResolver
{
    /// <summary>
    /// Mode from the hierarchy, deepest level first: project+tool, project+group, connection+tool,
    /// connection+group, tool, group, default. The System group is always Allowed.
    /// </summary>
    public static PermissionMode FromHierarchy(PermissionSettings s, string tool, ToolGroup group, string? connection, string? project)
    {
        if (group == ToolGroup.System)
        {
            return PermissionMode.Allowed;
        }

        if (connection is not null && project is not null
            && s.Projects.TryGetValue(PermissionSettings.ProjectKey(connection, project), out var p))
        {
            if (p.Tools.TryGetValue(tool, out var m))
            {
                return m;
            }

            if (p.Groups.TryGetValue(group, out m))
            {
                return m;
            }
        }

        if (connection is not null && s.Connections.TryGetValue(connection, out var c))
        {
            if (c.Tools.TryGetValue(tool, out var m))
            {
                return m;
            }

            if (c.Groups.TryGetValue(group, out m))
            {
                return m;
            }
        }

        if (s.Global.Tools.TryGetValue(tool, out var gt))
        {
            return gt;
        }

        return s.Global.Groups.TryGetValue(group, out var gg) ? gg : group.Default();
    }

    /// <summary>
    /// Most restrictive of hierarchy, write switch, effective rights and visibility. A mode can
    /// restrict the token's rights, never extend them.
    /// </summary>
    public static EffectiveMode Effective(PermissionSettings s, string tool, ToolGroup group, Connection? connection, ProjectSettings? project)
    {
        if (group == ToolGroup.System && project is null)
        {
            return EffectiveMode.Allowed;
        }

        if (project is not null)
        {
            if (!project.Visible)
            {
                return new(PermissionMode.Blocked, $"No access to {project.Id}");
            }

            if (project.Read == Right.No)
            {
                return new(PermissionMode.Blocked, $"No read access to {project.Id}");
            }

            var learned = string.Equals(tool, global::PolarionMcp.Core.Tools.LinkTools.SetLinksName, StringComparison.Ordinal) ? project.Links : project.Write;
            if (group.IsWrite() && (!project.WriteEnabled || learned == Right.No))
            {
                return new(PermissionMode.Blocked, $"Blocked for {project.Id}");
            }
        }

        var mode = FromHierarchy(s, tool, group, connection?.ShortName, project?.Id);
        return mode == PermissionMode.Blocked ? new(PermissionMode.Blocked, "Tool blocked") : new(mode);
    }
}

/// <summary>permissions.json; missing file = defaults. System entries are ignored with a warning.</summary>
public sealed class PermissionStore(AppPaths paths)
{
    private readonly object _gate = new();
    private PermissionSettings? _cache;
    private DateTime _stamp;

    public DateTime Stamp => File.Exists(paths.PermissionsFile) ? File.GetLastWriteTimeUtc(paths.PermissionsFile) : DateTime.MinValue;

    /// <summary>Warnings from the last load (e.g. "System group is not configurable").</summary>
    public IReadOnlyList<string> Warnings { get; private set; } = [];

    public PermissionSettings Get()
    {
        lock (_gate)
        {
            var stamp = Stamp;
            if (_cache is not null && stamp == _stamp)
            {
                return _cache;
            }

            var warnings = new List<string>();
            var s = Read();
            StripSystem(s, warnings);
            Warnings = warnings;
            _cache = s;
            _stamp = stamp;
            return s;
        }
    }

    public void Save(PermissionSettings settings)
    {
        FileUtil.WithMutex($@"Local\PolarionMcp-config-{paths.RootHash}", () =>
        {
            paths.EnsureCreated();
            FileUtil.WriteAllTextAtomic(paths.PermissionsFile, JsonSerializer.Serialize(settings, Json.File));
        });
        lock (_gate)
        {
            _cache = null;
        }
    }

    private PermissionSettings Read()
    {
        if (!File.Exists(paths.PermissionsFile))
        {
            return new PermissionSettings();
        }

        try
        {
            using var fs = new FileStream(paths.PermissionsFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var s = JsonSerializer.Deserialize<PermissionSettings>(fs, Json.File) ?? new PermissionSettings();
            // Dictionaries from JSON lose the case-insensitive comparer.
            s.Connections = new(s.Connections, StringComparer.OrdinalIgnoreCase);
            s.Projects = new(s.Projects, StringComparer.OrdinalIgnoreCase);
            foreach (var level in s.Connections.Values.Concat(s.Projects.Values).Append(s.Global))
            {
                level.Tools = new(level.Tools, StringComparer.OrdinalIgnoreCase);
            }

            return s;
        }
        catch (JsonException ex)
        {
            throw new ConfigurationException($"permissions.json is not readable: {ex.Message}", ex);
        }
    }

    private static void StripSystem(PermissionSettings s, List<string> warnings)
    {
        foreach (var level in s.Connections.Values.Concat(s.Projects.Values).Append(s.Global))
        {
            if (level.Groups.Remove(ToolGroup.System))
            {
                warnings.Add("The System group is not configurable – setting ignored");
            }

            foreach (var tool in level.Tools.Keys.Where(Tools.SystemToolNames.Contains).ToList())
            {
                level.Tools.Remove(tool);
                warnings.Add($"{tool} belongs to the System group and is not configurable – setting ignored");
            }
        }
    }
}

/// <summary>Names of the always-allowed tools (kept here so the store does not depend on the catalogue).</summary>
public static class Tools
{
    public static readonly HashSet<string> SystemToolNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "polarion_list_projects",
        "polarion_ping",
    };
}
