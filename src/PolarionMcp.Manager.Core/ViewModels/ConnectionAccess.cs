using System.Windows.Input;
using PolarionMcp.Core.Connections;

namespace PolarionMcp.Manager.Core.ViewModels;

/// <summary>Which right filters the project table (spec capability-detection, "Access drill-down in the Manager").</summary>
public enum AccessFilter
{
    None,
    Read,
    Write,
    Links,
}

/// <summary>One project of a connection with its rights, as the list and the project table show it.</summary>
public sealed record ProjectRow(string Connection, string Id, string Name, bool Visible, Right Read, Right Write, Right Links, bool WriteEnabled)
{
    public const string NotTested = "Not tested yet – the first change shows it.";
    public const string Refused = "Polarion refused it (403). Ask the Polarion admin.";
    public const string SwitchedOff = "Write switch is off – switch it on under Projects & fields.";
    public const string NoRead = "No read access with this token. Ask the Polarion admin.";

    /// <summary>Why the filtered right does not work; empty when the table is not filtered.</summary>
    public string Reason { get; init; } = "";

    public bool HasReason => Reason.Length > 0;

    public string ReadText => Read.Display();

    public ExpiryLevel ReadLevel => Level(Read, true);

    public string WriteText => WriteEnabled ? Write.Display() : "off";

    public ExpiryLevel WriteLevel => Level(Write, WriteEnabled);

    public string LinksText => WriteEnabled ? Links.Display() : "off";

    public ExpiryLevel LinksLevel => Level(Links, WriteEnabled);

    public static ProjectRow From(string connection, ProjectSettings p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new(connection, p.Id, p.Name.Length > 0 ? p.Name : p.Id, p.Visible, p.Read, p.Write, p.Links, p.WriteEnabled);
    }

    public static ExpiryLevel Level(Right right, bool enabled) => !enabled
        ? ExpiryLevel.Grey
        : right switch
        {
            Right.Yes => ExpiryLevel.Green,
            Right.No => ExpiryLevel.Red,
            _ => ExpiryLevel.Yellow,
        };

    /// <summary>True when the right works in this project.</summary>
    public bool Works(AccessFilter filter) => filter switch
    {
        AccessFilter.Read => Read == Right.Yes,
        AccessFilter.Write => WriteEnabled && Write == Right.Yes,
        AccessFilter.Links => WriteEnabled && Links == Right.Yes,
        _ => true,
    };

    /// <summary>The reason text of the drill-down for a right that does not work.</summary>
    public string ReasonFor(AccessFilter filter)
    {
        if (filter == AccessFilter.Read)
        {
            return Read == Right.No ? NoRead : NotTested;
        }

        if (!WriteEnabled)
        {
            return SwitchedOff;
        }

        return (filter == AccessFilter.Links ? Links : Write) == Right.No ? Refused : NotTested;
    }
}

/// <summary>A tile of "What this token can do" (spec capability-detection, "Access summary in the Manager").</summary>
public sealed record AccessTile(string Title, AccessFilter Filter, ExpiryLevel Level, string State, string Summary, bool Selected, ICommand? Command)
{
    public bool Clickable => Level != ExpiryLevel.Green;

    /// <summary>Counts the visible projects where the right works.</summary>
    public static AccessTile For(string title, AccessFilter filter, IReadOnlyList<ProjectRow> projects, AccessFilter current, ICommand? command)
    {
        ArgumentNullException.ThrowIfNull(projects);
        var visible = projects.Where(p => p.Visible).ToList();
        var works = visible.Count(p => p.Works(filter));
        var refused = visible.Count(p => filter switch
        {
            AccessFilter.Read => p.Read == Right.No,
            AccessFilter.Links => p.WriteEnabled && p.Links == Right.No,
            _ => p.WriteEnabled && p.Write == Right.No,
        });
        var level = visible.Count == 0 || works == visible.Count
            ? ExpiryLevel.Green
            : refused == visible.Count ? ExpiryLevel.Red : ExpiryLevel.Yellow;
        var state = level switch
        {
            ExpiryLevel.Green => "Works",
            ExpiryLevel.Red => "Blocked",
            _ => "Partly",
        };
        var summary = level == ExpiryLevel.Green
            ? visible.Count == 1 ? "The project" : $"All {visible.Count} projects"
            : $"{works} of {visible.Count} projects";
        return new(title, filter, level, state, summary, current == filter, level == ExpiryLevel.Green ? null : command);
    }
}
