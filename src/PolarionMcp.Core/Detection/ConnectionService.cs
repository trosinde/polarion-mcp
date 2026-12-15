using System.Globalization;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Core.Detection;

/// <summary>What a connection add, test or token change did.</summary>
/// <param name="Ok">The step reached its goal (saved, replaced, or the test passed).</param>
/// <param name="Connection">The stored connection after the step; null when nothing was saved.</param>
/// <param name="Errors">Messages for the user, such as "401 Token expired or invalid" and "Nothing saved.".</param>
/// <param name="Warnings">Non-fatal notes, such as an incomplete type detection.</param>
public sealed record ConnectionResult(bool Ok, Connection? Connection, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

/// <summary>
/// Adds, tests and re-keys connections with the capability and type detection (spec connections,
/// "Connection command"). Shared by <c>polarion-mcp connection</c> and the Manager.
/// </summary>
public sealed class ConnectionService(ConnectionStore store, IPolarionClientFactory clients, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public ConnectionStore Store => store;

    /// <summary>
    /// Tests the token and saves the connection only if Polarion accepted it. <paramref name="projects"/>
    /// (plus a project in a pasted project URL) are read one by one when the token may not list all projects.
    /// </summary>
    public async Task<ConnectionResult> AddAsync(string shortName, string url, string token, DateOnly? expires, CancellationToken ct,
        IEnumerable<string>? projects = null)
    {
        var candidate = new Connection
        {
            ShortName = ConnectionRules.NormalizeShortName(shortName),
            Url = ConnectionRules.NormalizeUrl(url),
            TokenExpires = expires,
        };
        var named = (projects ?? []).Select(ProjectId).Append(ConnectionRules.ProjectFromUrl(url))
            .Select(p => p?.Trim()).Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase);
        candidate.Projects.AddRange(named.Select(p => new ProjectSettings { Id = p!, Name = p!, Read = Right.Unknown }));
        if (store.Find(candidate.ShortName) is not null)
        {
            throw new ConfigurationException($"Short name “{candidate.ShortName}” is already in use");
        }

        RequireToken(token);
        var outcome = await new CapabilityDetector(_time).DetectAsync(clients.Create(candidate, token), ct).ConfigureAwait(false);
        if (outcome.Unauthorized || !outcome.Result.RestAvailable)
        {
            return new(false, null, [outcome.Result.Error ?? "Connection test failed", "Nothing saved."], []);
        }

        store.Add(candidate.ShortName, candidate.Url, token, expires, c => CapabilityDetector.Apply(c, outcome));
        var warnings = await DetectTypesAsync(candidate.ShortName, ct).ConfigureAwait(false);
        return new(true, store.Find(candidate.ShortName), [], warnings);
    }

    /// <summary>Tests the new token and replaces the stored one only if Polarion accepted it.</summary>
    public async Task<ConnectionResult> SetTokenAsync(string shortName, string token, DateOnly? expires, CancellationToken ct)
    {
        var connection = store.Find(shortName) ?? throw new ConfigurationException($"Unknown connection “{shortName}”");
        RequireToken(token);
        var outcome = await new CapabilityDetector(_time).DetectAsync(clients.Create(connection, token), ct).ConfigureAwait(false);
        if (outcome.Unauthorized)
        {
            return new(false, connection, [outcome.Result.Error ?? "Connection test failed", "Token not replaced."], []);
        }

        store.SetToken(connection.ShortName, token, expires);
        store.Update(doc =>
        {
            var c = ConnectionStore.Require(doc, connection.ShortName);
            CapabilityDetector.Apply(c, outcome);
            RightsLearning.Reset(c);
        });
        var warnings = await DetectTypesAsync(connection.ShortName, ct).ConfigureAwait(false);
        return new(true, store.Find(connection.ShortName), [], warnings);
    }

    /// <summary>Repeats the detection with the stored token and saves its result.</summary>
    public async Task<ConnectionResult> TestAsync(string shortName, CancellationToken ct)
    {
        var connection = store.Find(shortName) ?? throw new ConfigurationException($"Unknown connection “{shortName}”");
        string token;
        try
        {
            token = store.ReadToken(connection);
        }
        catch (SecretUnreadableException)
        {
            return new(false, connection, [SecretUnreadableException.ShortText], []);
        }

        var outcome = await new CapabilityDetector(_time).DetectAsync(clients.Create(connection, token), ct).ConfigureAwait(false);
        store.Update(doc => CapabilityDetector.Apply(ConnectionStore.Require(doc, connection.ShortName), outcome));
        var warnings = await DetectTypesAsync(connection.ShortName, ct).ConfigureAwait(false);
        var updated = store.Find(connection.ShortName);
        return new(outcome.Result.Error is null, updated, [], warnings);
    }

    /// <summary>Adds a project by ID or project URL (for tokens that may not list projects) and repeats the detection.</summary>
    public async Task<ConnectionResult> AddProjectAsync(string shortName, string projectId, CancellationToken ct)
    {
        var connection = store.Find(shortName) ?? throw new ConfigurationException($"Unknown connection “{shortName}”");
        var id = ProjectId(projectId);
        if (id.Length == 0)
        {
            throw new ConfigurationException("No project ID given.");
        }

        var added = connection.FindProject(id) is null;
        if (added)
        {
            store.Update(doc => ConnectionStore.Require(doc, connection.ShortName).Projects
                .Add(new ProjectSettings { Id = id, Name = id, Read = Right.Unknown }));
        }

        var result = await TestAsync(connection.ShortName, ct).ConfigureAwait(false);
        if (result.Connection?.FindProject(id) is not { Read: Right.Yes })
        {
            if (added)
            {
                store.Update(doc => ConnectionStore.Require(doc, connection.ShortName).Projects
                    .RemoveAll(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)));
            }

            return result with { Ok = false, Errors = [.. result.Errors, $"Project “{id}” is not readable with this token"] };
        }

        return result;
    }

    public const string LastProjectKept = "A connection needs at least one project when the token may not list projects";

    /// <summary>Removes a project and its settings (spec connections, "Remove a project").</summary>
    public void RemoveProject(string shortName, string projectId)
    {
        var connection = store.Find(shortName) ?? throw new ConfigurationException($"Unknown connection “{shortName}”");
        var id = ProjectId(projectId);
        var project = connection.FindProject(id) ?? throw new ConfigurationException(
            $"Unknown project “{id}” in {connection.ShortName}. Projects: {string.Join(", ", connection.Projects.Select(p => p.Id))}");
        if (connection.Detection?.ProjectListScope == CapabilityDetector.ExplicitProjects && connection.Projects.Count <= 1)
        {
            throw new ConfigurationException(LastProjectKept);
        }

        store.Update(doc => ConnectionStore.Require(doc, connection.ShortName).Projects
            .RemoveAll(p => string.Equals(p.Id, project.Id, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>The report lines of the command line, also used by the Manager.</summary>
    public static IReadOnlyList<string> ReportLines(Connection c, DateOnly today)
    {
        var lines = new List<string>();
        var d = c.Detection;
        lines.Add($"Server            {(d?.Error is { } e ? e : $"reachable · {d?.DurationSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s")}");
        lines.Add($"Interface         {d?.Interface ?? "–"}");
        lines.Add($"Polarion version  {d?.Version ?? "unknown"}");
        lines.Add($"Page size (max.)  {d?.PageSizeLimit} per call");
        lines.Add($"Token             {ExpiryStatus.For(c, today).Text}");
        if (d is not null)
        {
            foreach (var f in Enum.GetValues<Feature>())
            {
                lines.Add($"  {f.Display(),-30} {FeatureText(d, f)}");
            }
        }

        lines.Add($"Projects readable {c.Projects.Count(p => p.Read == Right.Yes)}");
        if (d?.ProjectListScope == CapabilityDetector.ExplicitProjects)
        {
            lines.Add($"  token may not list projects – only named ones; add more with: polarion-mcp connection add-project {c.ShortName} <ID>");
        }

        var offered = c.Projects.Where(p => p.IsOffered).ToList();
        var withoutTypes = offered.Where(p => p.RequirementTypeIds.Count == 0).Select(p => p.Id).ToList();
        lines.Add($"Requirement types set for {offered.Count - withoutTypes.Count} of {offered.Count} projects");
        if (withoutTypes.Count > 0)
        {
            lines.Add($"  none in: {string.Join(", ", withoutTypes.Take(10))}{(withoutTypes.Count > 10 ? ", …" : "")} – set them with: polarion-mcp project types {c.ShortName}/<project> --set <types>");
        }

        return lines;
    }

    /// <summary>"yes", "no", "?" or, for the history, why it is not offered.</summary>
    public static string FeatureText(DetectionResult d, Feature f) => d[f] switch
    {
        FeatureState.Yes => "yes",
        FeatureState.No => f == Feature.History ? "not in REST API · postponed" : "no",
        _ => "?",
    };

    /// <summary>Full type and link role pass in the foreground (design D2 of add-polarion-tools).</summary>
    private async Task<IReadOnlyList<string>> DetectTypesAsync(string shortName, CancellationToken ct)
    {
        try
        {
            await new TypeDetector(store, clients, _time).DetectAsync(shortName, staleOnly: false, null, ct).ConfigureAwait(false);
            return [];
        }
        catch (PolarionException ex)
        {
            return [$"Type detection incomplete: {ex.Message}"];
        }
    }

    /// <summary>A project ID as typed, or the ID inside a pasted project URL.</summary>
    private static string ProjectId(string input) => ConnectionRules.ProjectFromUrl(input) ?? input.Trim();

    private static void RequireToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ConfigurationException("No token given.");
        }
    }
}
