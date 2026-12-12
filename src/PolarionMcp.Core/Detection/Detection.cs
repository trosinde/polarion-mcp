using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Core.Detection;

/// <summary>Features the phase 1 tools depend on (spec capability-detection).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Feature>))]
public enum Feature
{
    BulkRead,
    ChangedSince,
    Links,
    FieldList,
    DocumentList,
    FieldsMetadata,
    History,
}

/// <summary>"yes", "no", or "?" when it could not be tested (e.g. empty project); "?" does not hide anything.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FeatureState>))]
public enum FeatureState
{
    Yes,
    No,
    Unknown,
}

public static class FeatureText
{
    public static string Display(this Feature f) => f switch
    {
        Feature.BulkRead => "read requirements in bulk",
        Feature.ChangedSince => "filter «changed since»",
        Feature.Links => "links & link types",
        Feature.FieldList => "field list & allowed values",
        Feature.DocumentList => "document list",
        Feature.FieldsMetadata => "fields metadata",
        Feature.History => "change history",
        _ => f.ToString(),
    };
}

/// <summary>Stored result of the last detection of one connection.</summary>
public sealed class DetectionResult
{
    public const string RestInterface = "REST API v1";

    public DateTimeOffset At { get; set; }

    /// <summary>"REST API v1", or null when the REST API did not answer.</summary>
    public string? Interface { get; set; }

    /// <summary>Polarion version when the instance reports it; null = unknown.</summary>
    public string? Version { get; set; }

    public int PageSizeLimit { get; set; } = PolarionClient.DefaultPageSize;

    public Dictionary<Feature, FeatureState> Features { get; set; } = [];

    /// <summary>Why the detection failed (no REST API, 401, unreachable); null on success.</summary>
    public string? Error { get; set; }

    public double DurationSeconds { get; set; }

    /// <summary>Which candidate path answered for the fields metadata ("project" or "global"); null = none.</summary>
    public string? FieldsMetadataScope { get; set; }

    /// <summary>How documents are listed ("project": all documents, or "default-space"); null = none.</summary>
    public string? DocumentListScope { get; set; }

    /// <summary>"explicit" when the token may not list projects and only the named ones were read; null = full list.</summary>
    public string? ProjectListScope { get; set; }

    [JsonIgnore]
    public bool RestAvailable => Interface is not null;

    public FeatureState this[Feature feature] =>
        !RestAvailable ? FeatureState.No : Features.GetValueOrDefault(feature, FeatureState.Unknown);

    /// <summary>A tool needing the feature is offered unless the feature was found missing.</summary>
    public bool Offers(Feature feature) => this[feature] != FeatureState.No;
}

/// <summary>
/// Detects what a Polarion instance and token can do, with GET calls only (design D5), and merges
/// the readable projects into the connection without overwriting settings.
/// </summary>
public sealed class CapabilityDetector(TimeProvider? time = null)
{
    public const int MaxProjects = 10_000;
    public const string NotAvailable = "Polarion REST API not available on this server";
    public const string ExplicitProjects = "explicit";

    public const string ProjectListForbidden =
        "403 The token may not list projects – name the project: --project <ID>, or paste a project URL (…/polarion/#/project/<ID>)";

    private const int PageSizeProbe = 1000;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Runs the detection; never throws for Polarion errors (they land in <see cref="DetectionResult.Error"/>).</summary>
    public async Task<DetectionOutcome> DetectAsync(PolarionClient client, CancellationToken ct)
    {
        var started = _time.GetTimestamp();
        var result = new DetectionResult { At = _time.GetUtcNow() };
        var projects = new List<(string Id, string Name)>();
        var unauthorized = false;
        try
        {
            var first = await client.GetRawAsync("/projects?page%5Bsize%5D=1", ct).ConfigureAwait(false);
            if (first.Status == HttpStatusCode.Unauthorized)
            {
                unauthorized = true;
                result.Error = "401 Token expired or invalid";
                return new DetectionOutcome(result, null, unauthorized);
            }

            if (first.Status == HttpStatusCode.Forbidden)
            {
                // The token may not list all projects: fall back to the projects named by the user.
                var explicitOutcome = await DetectExplicitProjectsAsync(client, result, projects, ct).ConfigureAwait(false);
                if (explicitOutcome is not null)
                {
                    return explicitOutcome;
                }
            }
            else if ((int)first.Status >= 500 || first.Status is HttpStatusCode.TooManyRequests)
            {
                result.Error = client.Map(first.Status, first.Body).Message;
                return new DetectionOutcome(result, null, unauthorized);
            }
            else if (first.Status != HttpStatusCode.OK || !IsJsonApi(first.Body))
            {
                result.Error = NotAvailable;
                return new DetectionOutcome(result, null, unauthorized);
            }
            else
            {
                result.Interface = DetectionResult.RestInterface;
                result.Version = VersionFrom(first);
                result.PageSizeLimit = await DetectPageSizeAsync(client, ct).ConfigureAwait(false);
                client.PageSizeLimit = result.PageSizeLimit;

                var all = await client.GetAllAsync("/projects", MaxProjects, ct).ConfigureAwait(false);
                projects.AddRange(all.Items.Select(p => (Id: Str(p, "id") ?? "", Name: Attr(p, "name") ?? Str(p, "id") ?? ""))
                    .Where(p => p.Id.Length > 0));
            }

            await DetectFeaturesAsync(client, projects, result, ct).ConfigureAwait(false);
            return new DetectionOutcome(result, projects, unauthorized);
        }
        catch (PolarionException ex)
        {
            unauthorized |= ex.IsUnauthorized;
            result.Error = ex.Message;
            return new DetectionOutcome(result, result.RestAvailable ? projects : null, unauthorized);
        }
        finally
        {
            result.DurationSeconds = Math.Round(_time.GetElapsedTime(started).TotalSeconds, 2);
        }
    }

    /// <summary>
    /// Stores the detection result and merges projects (spec "Project discovery"): new projects get
    /// defaults, known ones keep their settings, projects no longer listed get Read "no".
    /// </summary>
    public static void Apply(Connection connection, DetectionOutcome outcome)
    {
        var transient = outcome.Result.Error is { } error && error != NotAvailable && !outcome.Result.RestAvailable;
        if (transient && connection.Detection is { RestAvailable: true } previous)
        {
            // Unreachable, timeout, 503, 401: keep the last good result (design D5), note the error.
            // The tools then still call Polarion and report its answer, "401 Token expired or invalid"
            // included, instead of "REST API not available".
            previous.Error = outcome.Result.Error;
            if (outcome.Unauthorized)
            {
                connection.Unauthorized ??= outcome.Result.At;
            }

            return;
        }

        connection.Detection = outcome.Result;
        if (outcome.Unauthorized)
        {
            connection.Unauthorized ??= outcome.Result.At;
            return;
        }

        if (outcome.Result.Error is null)
        {
            connection.Unauthorized = null;
        }

        if (outcome.Projects is null)
        {
            return;
        }

        var readable = outcome.Projects.ToDictionary(p => p.Id, p => p.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var known in connection.Projects)
        {
            if (readable.Remove(known.Id, out var name))
            {
                known.Read = Right.Yes;
                if (!string.IsNullOrEmpty(name))
                {
                    known.Name = name;
                }
            }
            else
            {
                known.Read = Right.No;
            }
        }

        foreach (var (id, name) in outcome.Projects.Where(p => readable.ContainsKey(p.Id)))
        {
            connection.Projects.Add(new ProjectSettings { Id = id, Name = name, Visible = true, WriteEnabled = false, Read = Right.Yes, Write = Right.Unknown });
        }
    }

    /// <summary>
    /// 403 on the project list: reads the projects already known to the connection one by one.
    /// Returns an outcome to stop the detection, or null when at least one project is readable.
    /// </summary>
    private static async Task<DetectionOutcome?> DetectExplicitProjectsAsync(PolarionClient client, DetectionResult result,
        List<(string Id, string Name)> projects, CancellationToken ct)
    {
        var candidates = client.Connection.Projects.Select(p => p.Id).Where(id => id.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (candidates.Count == 0)
        {
            result.Error = ProjectListForbidden;
            return new DetectionOutcome(result, null, false);
        }

        RawResponse? firstOk = null;
        foreach (var id in candidates)
        {
            var r = await client.GetRawAsync($"/projects/{Uri.EscapeDataString(id)}", ct).ConfigureAwait(false);
            if (r.Status == HttpStatusCode.Unauthorized)
            {
                result.Error = "401 Token expired or invalid";
                return new DetectionOutcome(result, null, true);
            }

            if (r.Status != HttpStatusCode.OK || !IsJsonApi(r.Body))
            {
                continue;
            }

            using var doc = JsonDocument.Parse(r.Body);
            var data = doc.RootElement.GetProperty("data");
            projects.Add((Str(data, "id") ?? id, Attr(data, "name") ?? id));
            firstOk ??= r;
        }

        if (firstOk is null)
        {
            result.Error = $"403 No access to project(s) {string.Join(", ", candidates)}";
            return new DetectionOutcome(result, null, false);
        }

        result.Interface = DetectionResult.RestInterface;
        result.Version = VersionFrom(firstOk);
        result.ProjectListScope = ExplicitProjects;
        return null;
    }

    private static async Task<int> DetectPageSizeAsync(PolarionClient client, CancellationToken ct)
    {
        var r = await client.GetRawAsync($"/projects?page%5Bsize%5D={PageSizeProbe}&page%5Bnumber%5D=1", ct).ConfigureAwait(false);
        if (r.Status != HttpStatusCode.OK)
        {
            return PolarionClient.DefaultPageSize;
        }

        using var doc = JsonDocument.Parse(r.Body);
        var count = doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array ? d.GetArrayLength() : 0;
        var total = doc.RootElement.TryGetProperty("meta", out var m) && m.TryGetProperty("totalCount", out var t) && t.TryGetInt32(out var tv) ? tv : count;
        // Fewer items than asked and than exist: the instance capped the page silently.
        return count < Math.Min(total, PageSizeProbe) && count > 0 ? count : PageSizeProbe;
    }

    private static async Task DetectFeaturesAsync(PolarionClient client, List<(string Id, string Name)> projects, DetectionResult result, CancellationToken ct)
    {
        foreach (var f in Enum.GetValues<Feature>())
        {
            result.Features[f] = FeatureState.Unknown;
        }

        // Concept, path C: history waits for Siemens to offer it in the REST API.
        result.Features[Feature.History] = FeatureState.No;

        // Feature checks need one project with work items; try a few projects at most.
        foreach (var (projectId, _) in projects.Take(5))
        {
            var p = Uri.EscapeDataString(projectId);
            var list = await client.GetRawAsync($"/projects/{p}/workitems?page%5Bsize%5D=2&fields%5Bworkitems%5D=%40basic", ct).ConfigureAwait(false);
            if (list.Status != HttpStatusCode.OK)
            {
                continue;
            }

            var ids = WorkItemIds(list.Body);
            if (ids.Count == 0)
            {
                continue;
            }

            var query = Uri.EscapeDataString($"id:({string.Join(' ', ids)})");
            result.Features[Feature.BulkRead] = await OkAsync(client, $"/projects/{p}/workitems?query={query}&fields%5Bworkitems%5D=%40basic&page%5Bsize%5D=2", ct).ConfigureAwait(false);

            var since = Uri.EscapeDataString("updated:[20000101 TO 30000101]");
            result.Features[Feature.ChangedSince] = await OkAsync(client, $"/projects/{p}/workitems?query={since}&page%5Bsize%5D=1", ct).ConfigureAwait(false);

            result.Features[Feature.Links] = await OkAsync(client, $"/projects/{p}/workitems/{Uri.EscapeDataString(ids[0])}/linkedworkitems?page%5Bsize%5D=1", ct).ConfigureAwait(false);

            result.Features[Feature.FieldList] = await OkAsync(client, $"/projects/{p}/workitems/fields/status/actions/getAvailableOptions?page%5Bsize%5D=1", ct).ConfigureAwait(false);

            var type = FirstType(list.Body);
            if (type is not null)
            {
                (result.Features[Feature.FieldsMetadata], result.FieldsMetadataScope) =
                    await FirstOkAsync(client, PolarionPaths.FieldsMetadata(projectId, type), ct).ConfigureAwait(false);
            }

            (result.Features[Feature.DocumentList], result.DocumentListScope) =
                await FirstOkAsync(client, PolarionPaths.DocumentListProbes(projectId), ct).ConfigureAwait(false);
            return;
        }
    }

    /// <summary>Tries candidate paths: the first 200 decides "yes"; all "no" (404, 400 …) decide "no".</summary>
    private static async Task<(FeatureState, string?)> FirstOkAsync(PolarionClient client, IEnumerable<(string Scope, string Path)> candidates, CancellationToken ct)
    {
        var state = FeatureState.No;
        foreach (var (scope, path) in candidates)
        {
            var r = await OkAsync(client, path, ct).ConfigureAwait(false);
            if (r == FeatureState.Yes)
            {
                return (FeatureState.Yes, scope);
            }

            if (r == FeatureState.Unknown)
            {
                state = FeatureState.Unknown;
            }
        }

        return (state, null);
    }

    /// <summary>The type of the first work item of a list (attributes.type), if the list carries it.</summary>
    internal static string? FirstType(string body)
    {
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        return data.EnumerateArray().Select(e => Attr(e, "type")).FirstOrDefault(t => !string.IsNullOrEmpty(t));
    }

    private static async Task<FeatureState> OkAsync(PolarionClient client, string path, CancellationToken ct)
    {
        var r = await client.GetRawAsync(path, ct).ConfigureAwait(false);
        return r.Status switch
        {
            HttpStatusCode.OK => FeatureState.Yes,
            HttpStatusCode.Unauthorized => throw client.Map(r.Status, r.Body),
            HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.Forbidden => FeatureState.Unknown,
            _ => FeatureState.No,
        };
    }

    /// <summary>Work item IDs ("WI-1") from a JSON:API list; resource ids look like "PROJ/WI-1".</summary>
    internal static List<string> WorkItemIds(string body)
    {
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return data.EnumerateArray()
            .Select(e => Str(e, "id"))
            .Where(id => !string.IsNullOrEmpty(id))
            .Select(id => id![(id!.LastIndexOf('/') + 1)..])
            .ToList();
    }

    private static string? VersionFrom(RawResponse r)
    {
        if (r.Headers is null)
        {
            return null;
        }

        foreach (var name in new[] { "X-Polarion-Version", "X-Polarion-Server-Version" })
        {
            if (r.Headers.TryGetValues(name, out var values) && values.FirstOrDefault() is { Length: > 0 } v)
            {
                return v;
            }
        }

        return null;
    }

    private static bool IsJsonApi(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("data", out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static string? Attr(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty("attributes", out var a) ? Str(a, name) : null;
}

/// <summary>Result of one detection run.</summary>
/// <param name="Projects">Readable projects; null when they could not be listed (keep the stored ones).</param>
public sealed record DetectionOutcome(DetectionResult Result, IReadOnlyList<(string Id, string Name)>? Projects, bool Unauthorized);
