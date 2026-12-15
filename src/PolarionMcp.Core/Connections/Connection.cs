using System.Text.Json.Serialization;
using PolarionMcp.Core.Detection;
using System.Text.RegularExpressions;

namespace PolarionMcp.Core.Connections;

/// <summary>Content of connections.json (schema 1).</summary>
public sealed class ConnectionsDocument
{
    public const int CurrentSchema = 1;

    public int Schema { get; set; } = CurrentSchema;

    public List<Connection> Connections { get; set; } = [];
}

/// <summary>One Polarion server with one token. Projects are discovered, never typed in.</summary>
public sealed class Connection
{
    public const int DefaultReminderDays = 14;

    /// <summary>Stable id; the token file is named after it, so a rename does not touch the secret.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string ShortName { get; set; } = "";

    public string Url { get; set; } = "";

    public DateOnly? TokenExpires { get; set; }

    public int ReminderDays { get; set; } = DefaultReminderDays;

    /// <summary>Set by a 401 from a call or test; cleared by a successful test or a new token.</summary>
    public DateTimeOffset? Unauthorized { get; set; }

    public DetectionResult? Detection { get; set; }

    public List<ProjectSettings> Projects { get; set; } = [];

    public ProjectSettings? FindProject(string projectId) =>
        Projects.FirstOrDefault(p => string.Equals(p.Id, projectId, StringComparison.OrdinalIgnoreCase));

    /// <summary>"https://host/polarion" without trailing slash.</summary>
    public string BaseUrl => Url.TrimEnd('/');
}

/// <summary>Settings of one discovered project. Kept across detections (spec capability-detection).</summary>
public sealed class ProjectSettings
{
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    public bool Visible { get; set; } = true;

    /// <summary>Phase 2: off blocks every write tool in this project. New projects start with off.</summary>
    public bool WriteEnabled { get; set; }

    public Right Read { get; set; } = Right.Yes;

    /// <summary>Field values, new and deleted requirements; learned from real writes (spec capability-detection).</summary>
    public Right Write { get; set; } = Right.Unknown;

    /// <summary>Creating and deleting links; learned from real writes (spec capability-detection).</summary>
    public Right Links { get; set; } = Right.Unknown;

    /// <summary>When Write or Links last changed through a real write.</summary>
    public DateTimeOffset? RightsLearnedAt { get; set; }

    /// <summary>Work item types of the project (ID and name); null until the type detection ran.</summary>
    public List<NamedValue>? WorkItemTypes { get; set; }

    /// <summary>Link roles of the project; empty when the instance does not report them.</summary>
    public List<NamedValue>? LinkRoles { get; set; }

    /// <summary>Type IDs that count as requirements (spec requirement-types).</summary>
    public List<string>? RequirementTypes { get; set; }

    /// <summary>Auto: recomputed by the detection; Manual: set by the user and never overwritten.</summary>
    public MappingSource? RequirementTypesSource { get; set; }

    public DateTimeOffset? TypesDetectedAt { get; set; }

    /// <summary>The requirement types, empty when none are set.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> RequirementTypeIds => RequirementTypes ?? [];

    /// <summary>Readable, visible and therefore offered to the tools.</summary>
    [JsonIgnore]
    public bool IsOffered => Visible && Read == Right.Yes;
}

/// <summary>An ID with its display name (work item type, link role).</summary>
public sealed record NamedValue(string Id, string Name);

[JsonConverter(typeof(JsonStringEnumConverter<MappingSource>))]
public enum MappingSource
{
    [JsonStringEnumMemberName("auto")]
    Auto,
    [JsonStringEnumMemberName("manual")]
    Manual,
}

/// <summary>Effective right of the token: "yes", "no", "?" (not testable).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Right>))]
public enum Right
{
    Yes,
    No,
    Unknown,
}

/// <summary>What a write changes: requirements (fields, create, delete) or links.</summary>
public enum RightKind
{
    Write,
    Links,
}

public static class RightText
{
    public static string Display(this Right right) => right switch
    {
        Right.Yes => "yes",
        Right.No => "no",
        _ => "?",
    };
}

/// <summary>Validation rules of connections (spec connections, "Connection definition").</summary>
public static partial class ConnectionRules
{
    public const string ShortNameRule =
        "Short name: 2–16 characters, letters, digits, - and _, starts with a letter";

    public static string NormalizeShortName(string shortName)
    {
        var s = shortName.Trim();
        if (!ShortNamePattern().IsMatch(s))
        {
            throw new ConfigurationException(ShortNameRule);
        }

        return s.ToUpperInvariant();
    }

    public static string NormalizeUrl(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            throw new ConfigurationException($"Not a valid URL: {url}");
        }

        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new ConfigurationException("Only HTTPS URLs are allowed");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ConfigurationException("The URL must not contain a user name");
        }

        // Any Polarion URL a user may paste (portal root, "/polarion/#/project/X/home", ".../rest/v1/...")
        // is reduced to the context path; query and fragment are dropped.
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        var polarion = segments.FindIndex(s => s.Equals("polarion", StringComparison.OrdinalIgnoreCase));
        var rest = segments.FindIndex(s => s.Equals("rest", StringComparison.OrdinalIgnoreCase));
        if (polarion >= 0)
        {
            segments = segments[..(polarion + 1)];
        }
        else if (rest >= 0)
        {
            segments = segments[..rest];
        }

        if (segments.Count == 0)
        {
            segments.Add("polarion");
        }

        return $"{uri.GetLeftPart(UriPartial.Authority)}/{string.Join('/', segments)}";
    }

    /// <summary>The project ID of a pasted Polarion web URL ("…/polarion/#/project/Pinguin/home"); null = none.</summary>
    public static string? ProjectFromUrl(string url)
    {
        var m = ProjectInUrlPattern().Match(url);
        return m.Success ? Uri.UnescapeDataString(m.Groups[1].Value) : null;
    }

    [GeneratedRegex("#/project/([^/?#]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ProjectInUrlPattern();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_-]{1,15}$")]
    private static partial Regex ShortNamePattern();
}

/// <summary>Invalid input or unreadable configuration; the message is shown to the user as is.</summary>
public sealed class ConfigurationException(string message, Exception? inner = null) : Exception(message, inner);
