namespace PolarionMcp.Core.Connections;

/// <summary>
/// Learns the write and link rights of a project from real writes (spec capability-detection,
/// "Effective rights per project"): accepted = yes, 403 = no. Never writes to test a right.
/// </summary>
public static class RightsLearning
{
    /// <summary>Stores the result; returns the new right when it changed, otherwise null.</summary>
    public static Right? Apply(ConnectionStore store, string connection, string project, RightKind kind, bool accepted, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(store);
        var value = accepted ? Right.Yes : Right.No;
        var current = store.Find(connection)?.FindProject(project);
        if (current is null || Get(current, kind) == value)
        {
            return null;
        }

        Right? changed = null;
        store.Update(doc =>
        {
            var p = ConnectionStore.Require(doc, connection).FindProject(project);
            if (p is null || Get(p, kind) == value)
            {
                return;
            }

            if (kind == RightKind.Links)
            {
                p.Links = value;
            }
            else
            {
                p.Write = value;
            }

            p.RightsLearnedAt = now;
            changed = value;
        });
        return changed;
    }

    /// <summary>A new token: every learned right of the connection is unknown again.</summary>
    public static void Reset(Connection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        foreach (var p in connection.Projects)
        {
            p.Write = Right.Unknown;
            p.Links = Right.Unknown;
            p.RightsLearnedAt = null;
        }
    }

    public static Right Get(ProjectSettings project, RightKind kind)
    {
        ArgumentNullException.ThrowIfNull(project);
        return kind == RightKind.Links ? project.Links : project.Write;
    }
}
