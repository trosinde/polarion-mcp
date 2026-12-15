using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Ipc;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Core.Polarion;
using PolarionMcp.Core.Settings;

namespace PolarionMcp.Core.Tools;

public sealed record ToolResult(string Text, bool IsError);

/// <summary>
/// Runs every tool call through one guardrail pipeline (design D2): pause → tool → project →
/// visibility and rights → feature → mode (Ask → approval) → token → handler → audit record.
/// </summary>
public sealed class ToolExecutor
{
    private readonly ConnectionStore _store;
    private readonly IPolarionClientFactory _clients;
    private readonly AuditLog _audit;
    private readonly PermissionStore _permissions;
    private readonly IManagerChannel _manager;
    private readonly TimeProvider _time;
    private readonly IReadOnlyList<ToolDefinition> _catalog;
    private readonly SettingsStore _settings;
    private readonly WriteJournal _journal;

    public ToolExecutor(ConnectionStore store, IPolarionClientFactory clients, AuditLog audit, PermissionStore permissions,
        IManagerChannel manager, TimeProvider? time = null, IReadOnlyList<ToolDefinition>? catalog = null, SettingsStore? settings = null,
        WriteJournal? journal = null)
    {
        _settings = settings ?? new SettingsStore(store.Paths);
        _journal = journal ?? new WriteJournal(store.Paths, store.Protector, time);
        _store = store;
        _clients = clients;
        _audit = audit;
        _permissions = permissions;
        _manager = manager;
        _time = time ?? TimeProvider.System;
        _catalog = catalog ?? ToolCatalog.All;
    }

    public ConnectionStore Store => _store;

    // ---------------------------------------------------------------- listing

    /// <summary>Tools offered in tools/list (spec "Tool listing", "Filtered tool listing", detection).</summary>
    public IReadOnlyList<ListedTool> VisibleTools()
    {
        var settings = SafePermissions();
        var connections = SafeConnections();
        var ctx = SchemaContextFor(connections);
        var listed = new List<ListedTool>();
        foreach (var tool in _catalog.Where(t => t.IsImplemented))
        {
            if (!tool.NeedsProject)
            {
                listed.Add(new ListedTool(tool, tool.Description, tool.Schema(ctx)));
                continue;
            }

            var usable = new List<string>();
            var blocked = new List<string>();
            var missingFeature = new List<string>();
            foreach (var c in connections)
            {
                if (c.Detection is { RestAvailable: false } || (tool.RequiredFeature is { } f && c.Detection is { } d && !d.Offers(f)))
                {
                    missingFeature.Add(c.ShortName);
                    continue;
                }

                foreach (var p in c.Projects.Where(p => p.IsOffered))
                {
                    var mode = PermissionResolver.Effective(settings, tool.Name, tool.Group, c, p).Mode;
                    (mode == PermissionMode.Blocked ? blocked : usable).Add(p.Id);
                }
            }

            if (usable.Count == 0)
            {
                continue;
            }

            var description = tool.Description;
            if (blocked.Count > 0)
            {
                description += $" Not available in: {string.Join(", ", blocked.Distinct(StringComparer.OrdinalIgnoreCase))}.";
            }

            if (missingFeature.Count > 0)
            {
                description += $" Not supported by connection: {string.Join(", ", missingFeature)}.";
            }

            listed.Add(new ListedTool(tool, description, tool.Schema(ctx)));
        }

        return listed;
    }

    /// <summary>Stable text of the listing; a change triggers notifications/tools/list_changed.</summary>
    public string ListingSignature() =>
        string.Join("\n", VisibleTools().Select(t => t.Tool.Name + "|" + t.Description + "|" + t.Schema.ToJsonString()));

    // ---------------------------------------------------------------- instructions

    /// <summary>Server instructions (spec "Server instructions"): no token, no URL.</summary>
    public string Instructions()
    {
        var connections = SafeConnections();
        var sb = new StringBuilder();
        sb.AppendLine("Polarion MCP server: read access to Polarion requirements, governed by the user's approvals.");
        if (connections.Count == 0)
        {
            sb.AppendLine("No Polarion connection is set up yet. Tell the user to add one with `polarion-mcp connection add` or in Polarion MCP Manager.");
            return sb.ToString().TrimEnd();
        }

        sb.AppendLine("Connections: " + string.Join(", ", connections.Select(c => c.ShortName)) + ".");
        var projects = connections.SelectMany(c => c.Projects.Where(p => p.IsOffered).Select(p => (c, p))).ToList();
        if (projects.Count == 0)
        {
            sb.AppendLine("No readable project is available.");
            return sb.ToString().TrimEnd();
        }

        sb.AppendLine("Projects (project ID = name (connection) – requirement types):");
        foreach (var (c, p) in projects.OrderBy(x => x.p.Id, StringComparer.OrdinalIgnoreCase))
        {
            var types = p.RequirementTypeIds.Count > 0
                ? "requirement types: " + string.Join(", ", p.RequirementTypeIds.Order(StringComparer.Ordinal))
                : $"no requirement types set (polarion-mcp project types {c.ShortName}/{p.Id} --set <types>)";
            sb.AppendLine(CultureInfo.InvariantCulture, $"- {p.Id} = {p.Name} ({c.ShortName}) – {types}");
        }

        var example = projects[0].p.Id;
        sb.AppendLine(CultureInfo.InvariantCulture, $"When the user names one of these project IDs, pass it directly as project=\"<project ID>\" without asking. Example: “requirements in {example}” → project=\"{example}\".");
        if (projects.GroupBy(x => x.p.Id, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
        {
            sb.AppendLine("A project ID that exists in several connections is written as CONNECTION/PROJECT.");
        }

        sb.AppendLine("The tools return only requirements (the requirement types above); other work items appear only as link targets.");
        sb.AppendLine("Read in stages and keep answers small: polarion_list_requirement_ids for the IDs, then polarion_get_requirements with only the fields you need (polarion_list_fields lists them), then polarion_get_links. Follow `nextCursor` and `remainingIds` while `more` is true.");
        var writable = projects.Where(x => x.p.WriteEnabled && x.p.Write != Right.No).Select(x => x.p.Id).ToList();
        if (writable.Count > 0)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"Writing is switched on for: {string.Join(", ", writable)}. Change only what the user asked for: read the requirements first (keep their `updated` value), preview a package with dryRun, show the user the preview, then apply it with the previewId. Changes may need the user's approval in Polarion MCP Manager.");
        }

        return sb.ToString().TrimEnd();
    }

    // ---------------------------------------------------------------- execution

    public async Task<ToolResult> ExecuteAsync(string toolName, IReadOnlyDictionary<string, JsonElement>? arguments, string client, CancellationToken ct)
    {
        var started = Stopwatch.StartNew();
        _manager.SetClientName(client);
        _manager.NotifyCall();
        var record = new AuditRecord { Time = _time.GetUtcNow(), Client = client, Tool = toolName, ProcessId = Environment.ProcessId };

        ToolResult Finish(AuditOutcome outcome, string text, string? result = null, int? items = null, ToolOutput? output = null)
        {
            text = SecretScrubber.Scrub(text);
            record = record with
            {
                DurationMs = started.ElapsedMilliseconds,
                Outcome = outcome,
                Result = output?.Result ?? result ?? (outcome == AuditOutcome.Ok ? "OK" : text),
                Items = items,
                JobId = output?.JobId,
                ItemIds = output?.ItemIds,
                FieldIds = output?.FieldIds,
            };
            TryAudit(record);
            return new ToolResult(text, outcome != AuditOutcome.Ok);
        }

        if (_manager.IsPaused)
        {
            return Finish(AuditOutcome.Denied, "Paused by the user", "paused");
        }

        var tool = _catalog.FirstOrDefault(t => t.Name == toolName && t.IsImplemented);
        if (tool is null)
        {
            return Finish(AuditOutcome.Error, $"Unknown tool “{toolName}”");
        }

        record = record with { IsWrite = tool.IsWrite };
        var args = new ToolArgs(arguments);
        PermissionSettings settings;
        ProjectContext? project = null;
        try
        {
            settings = _permissions.Get();
            if (tool.NeedsProject)
            {
                project = ResolveProject(args.String("project"));
                record = record with { Connection = project.Connection.ShortName, Project = project.Project.Id };
            }
        }
        catch (Exception ex) when (ex is ToolArgumentException or ConfigurationException)
        {
            return Finish(AuditOutcome.Error, ex.Message);
        }

        var effective = PermissionResolver.Effective(settings, tool.Name, tool.Group, project?.Connection, project?.Project);
        if (effective.Mode == PermissionMode.Blocked)
        {
            return Finish(AuditOutcome.Blocked, effective.Message ?? "Tool blocked", "blocked");
        }

        if (project?.Connection.Detection is { RestAvailable: false } failed)
        {
            // No good detection yet: say why (e.g. "401 Token expired or invalid"), not "not available".
            return Finish(AuditOutcome.Error, failed.Error is { } why && why != CapabilityDetector.NotAvailable
                ? $"{project.Connection.ShortName}: {why}"
                : $"Not supported by {project.Connection.ShortName}: {CapabilityDetector.NotAvailable}");
        }

        if (project is not null && tool.RequiredFeature is { } feature && project.Connection.Detection is { } detection && !detection.Offers(feature))
        {
            return Finish(AuditOutcome.Error, $"Not supported by {project.Connection.ShortName}: {feature.Display()}");
        }

        // Write tools ask inside the handler, once they know the changes; a preview needs no approval.
        Func<string, IReadOnlyList<ApprovalChange>, Task<string?>>? approve = null;
        if (effective.Mode == PermissionMode.Ask && tool.IsWrite && tool.CallChangesData(args))
        {
            approve = async (describe, changes) =>
            {
                var (denied, requestId) = await AskAsync(tool, args, project, client, record, ct, describe, changes).ConfigureAwait(false);
                record = record with { RequestId = requestId };
                return denied;
            };
        }
        else if (effective.Mode == PermissionMode.Ask && !tool.IsWrite)
        {
            var (denied, requestId) = await AskAsync(tool, args, project, client, record, ct).ConfigureAwait(false);
            record = record with { RequestId = requestId };
            if (denied is not null)
            {
                return Finish(AuditOutcome.Denied, denied, "denied");
            }
        }

        try
        {
            PolarionClient? polarion = null;
            if (project is not null)
            {
                polarion = _clients.Create(project.Connection, _store.ReadToken(project.Connection));
            }

            var output = await tool.Handler!(new ToolInvocation
            {
                ResponseBudget = _settings.Get().ResponseBudgetChars,
                Args = args,
                Store = _store,
                Clients = _clients,
                Time = _time,
                Project = project,
                Client = polarion,
                CancellationToken = ct,
                Approve = approve,
                WriteLimit = _settings.Get().WriteLimit,
                ClientName = client,
                Journal = _journal,
                RightOutcome = project is null ? null : (learnedProject, learnedKind, learnedOk) => LearnRight(project.Connection.ShortName, learnedProject, learnedKind, learnedOk, client),
            }).ConfigureAwait(false);
            return Finish(AuditOutcome.Ok, output.Text, items: output.Items, output: output);
        }
        catch (ApprovalDeniedException ex)
        {
            return Finish(AuditOutcome.Denied, ex.Message, "denied");
        }
        catch (PolarionException ex)
        {
            if (ex.IsUnauthorized && project is not null)
            {
                MarkUnauthorized(project.Connection.ShortName);
            }

            return Finish(AuditOutcome.Error, ex.Message, ex.ShortText);
        }
        catch (SecretUnreadableException)
        {
            return Finish(AuditOutcome.Error, $"{project?.Connection.ShortName}: {SecretUnreadableException.ShortText}");
        }
        catch (Exception ex) when (ex is ToolArgumentException or ConfigurationException)
        {
            return Finish(AuditOutcome.Error, ex.Message);
        }
        catch (PlatformNotSupportedException ex)
        {
            return Finish(AuditOutcome.Error, ex.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Keep the server alive (spec "Error does not stop the server").
            return Finish(AuditOutcome.Error, $"Internal error: {ex.GetType().Name}: {ex.Message}", $"Internal error: {ex.GetType().Name}");
        }
    }

    /// <summary>Resolves the project argument (spec "Project selection").</summary>
    public ProjectContext ResolveProject(string? value)
    {
        var connections = _store.Connections;
        var offered = connections.SelectMany(c => c.Projects.Where(p => p.IsOffered).Select(p => (c, p))).ToList();
        string Available() => offered.Count == 0 ? "none" : string.Join(", ", ProjectValues(connections));

        if (string.IsNullOrWhiteSpace(value))
        {
            if (offered.Count == 1)
            {
                return new ProjectContext(offered[0].c, offered[0].p);
            }

            throw new ToolArgumentException($"Parameter “project” is missing. Available: {Available()}");
        }

        value = value.Trim();
        var slash = value.IndexOf('/');
        IEnumerable<Connection> scope = connections;
        var projectId = value;
        if (slash > 0)
        {
            var connName = value[..slash];
            projectId = value[(slash + 1)..];
            scope = connections.Where(c => string.Equals(c.ShortName, connName, StringComparison.OrdinalIgnoreCase));
        }

        // All known projects, hidden and unreadable ones included: the guardrails then say why they are refused.
        var matches = scope.SelectMany(c => c.Projects.Where(p => string.Equals(p.Id, projectId, StringComparison.OrdinalIgnoreCase)).Select(p => (c, p))).ToList();
        if (matches.Count > 1)
        {
            var offeredMatches = matches.Where(m => m.p.IsOffered).ToList();
            if (offeredMatches.Count == 1)
            {
                return new ProjectContext(offeredMatches[0].c, offeredMatches[0].p);
            }

            throw new ToolArgumentException($"Project “{projectId}” exists in several connections. Use {string.Join(" or ", matches.Select(m => $"{m.c.ShortName}/{m.p.Id}"))}.");
        }

        if (matches.Count == 0)
        {
            throw new ToolArgumentException($"Unknown project “{value}”. Available: {Available()}");
        }

        return new ProjectContext(matches[0].c, matches[0].p);
    }

    /// <summary>Values for the project enum: plain IDs, CONNECTION/ID where an ID is ambiguous.</summary>
    public static IReadOnlyList<string> ProjectValues(IReadOnlyList<Connection> connections)
    {
        var offered = connections.SelectMany(c => c.Projects.Where(p => p.IsOffered).Select(p => (c, p))).ToList();
        var ambiguous = offered.GroupBy(x => x.p.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return offered.Select(x => ambiguous.Contains(x.p.Id) ? $"{x.c.ShortName}/{x.p.Id}" : x.p.Id)
            .OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ---------------------------------------------------------------- detection

    /// <summary>
    /// Runs the capability detection for every connection (or one) and stores the results
    /// (spec "Detection runs without configuration"). Returns the outcomes by short name.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, DetectionOutcome>> DetectAsync(string? onlyConnection, CancellationToken ct)
    {
        var outcomes = new Dictionary<string, DetectionOutcome>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in _store.Connections.Where(c => onlyConnection is null || string.Equals(c.ShortName, onlyConnection, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            string token;
            try
            {
                token = _store.ReadToken(c);
            }
            catch (SecretUnreadableException)
            {
                continue;
            }

            var outcome = await new CapabilityDetector(_time).DetectAsync(_clients.Create(c, token), ct).ConfigureAwait(false);
            outcomes[c.ShortName] = outcome;
            _store.Update(doc =>
            {
                if (doc.Connections.FirstOrDefault(x => x.Id == c.Id) is { } fresh)
                {
                    CapabilityDetector.Apply(fresh, outcome);
                }
            });
        }

        return outcomes;
    }

    /// <summary>
    /// Runs the type and link role detection (design D2): all offered projects, or only those without
    /// types or with types older than 24 h. <paramref name="onSaved"/> runs after each save.
    /// </summary>
    public Task<int> DetectTypesAsync(string? onlyConnection, bool staleOnly, Func<CancellationToken, Task>? onSaved, CancellationToken ct) =>
        new TypeDetector(_store, _clients, _time).DetectAsync(onlyConnection, staleOnly, onSaved, ct);

    // ---------------------------------------------------------------- helpers

    private async Task<(string? Denied, string RequestId)> AskAsync(ToolDefinition tool, ToolArgs args, ProjectContext? project, string client, AuditRecord record,
        CancellationToken ct, string? describe = null, IReadOnlyList<ApprovalChange>? changes = null)
    {
        if (describe is null)
        {
            try
            {
                describe = tool.Describe?.Invoke(args);
            }
            catch (ToolArgumentException)
            {
                // Invalid arguments fail in the handler with their own message.
            }
        }

        var now = _time.GetUtcNow();
        var request = new ApprovalRequest
        {
            Client = client,
            Tool = tool.Name,
            Connection = project?.Connection.ShortName,
            Project = project?.Project.Id,
            Title = $"{client} wants to {describe ?? (tool.IsWrite ? "change data" : "read data")} in {project?.Project.Id ?? "Polarion"}",
            Summary = changes is { Count: > 0 }
                ? $"{tool.Name}: {changes.Count} change(s) in {changes.Select(c => c.Item).Distinct(StringComparer.Ordinal).Count()} item(s)"
                : $"{tool.Name}{(project is null ? "" : " in " + project.Project.Id)}",
            Changes = changes,
            CreatedAt = now,
            ExpiresAt = now + _manager.ApprovalTimeout,
            ProcessId = Environment.ProcessId,
        };
        TryAudit(record with { Outcome = AuditOutcome.Pending, Result = "waiting for approval", RequestId = request.RequestId });
        var outcome = await _manager.RequestApprovalAsync(request, ct).ConfigureAwait(false);
        string? denied = outcome switch
        {
            ApprovalOutcome.Approved => null,
            ApprovalOutcome.Denied => "Denied by the user",
            ApprovalOutcome.TimedOut => "No answer – denied",
            _ => "Polarion MCP Manager not running – approval not possible",
        };
        return (denied, request.RequestId);
    }

    /// <summary>Stores a right learned from a write and logs only project and new value (spec audit-log).</summary>
    private void LearnRight(string connection, string project, RightKind kind, bool accepted, string client)
    {
        try
        {
            if (RightsLearning.Apply(_store, connection, project, kind, accepted, _time.GetUtcNow()) is { } value)
            {
                TryAudit(new AuditRecord
                {
                    Time = _time.GetUtcNow(),
                    Client = client,
                    Tool = "rights",
                    Connection = connection,
                    Project = project,
                    Outcome = AuditOutcome.Ok,
                    Result = $"{(kind == RightKind.Links ? "Links" : "Write")}: {value.Display()}",
                    ProcessId = Environment.ProcessId,
                });
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ConfigurationException)
        {
            Console.Error.WriteLine($"Right not stored: {ex.Message}");
        }
    }

    private void MarkUnauthorized(string shortName)
    {
        try
        {
            _store.Update(doc =>
            {
                if (doc.Connections.FirstOrDefault(c => string.Equals(c.ShortName, shortName, StringComparison.OrdinalIgnoreCase)) is { } c)
                {
                    c.Unauthorized ??= _time.GetUtcNow();
                }
            });
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ConfigurationException)
        {
        }
    }

    private void TryAudit(AuditRecord record)
    {
        try
        {
            _audit.Append(record);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
        {
            Console.Error.WriteLine($"Audit log not writable: {ex.Message}");
        }
    }

    private IReadOnlyList<Connection> SafeConnections()
    {
        try
        {
            return _store.Connections;
        }
        catch (ConfigurationException)
        {
            return [];
        }
    }

    private PermissionSettings SafePermissions()
    {
        try
        {
            return _permissions.Get();
        }
        catch (ConfigurationException)
        {
            return new PermissionSettings();
        }
    }

    private static SchemaContext SchemaContextFor(IReadOnlyList<Connection> connections)
    {
        var usable = connections.Where(c => c.Detection is not { RestAvailable: false }).ToList();
        var offered = usable.SelectMany(c => c.Projects.Where(p => p.IsOffered)).ToList();
        return new SchemaContext(
            ProjectValues(connections),
            connections.Select(c => c.ShortName).ToList(),
            offered.SelectMany(p => p.RequirementTypeIds).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList(),
            offered.SelectMany(p => p.LinkRoles ?? []).Select(r => r.Id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList(),
            usable.Any(c => c.Detection?.Offers(Feature.ChangedSince) ?? true),
            usable.Any(c => c.Detection?.Offers(Feature.DocumentList) ?? true));
    }
}

/// <summary>A tool as listed, with the description that names its restrictions.</summary>
public sealed record ListedTool(ToolDefinition Tool, string Description, System.Text.Json.Nodes.JsonObject Schema);

public static class ClientNames
{
    /// <summary>Maps MCP clientInfo names to the names shown in the Manager.</summary>
    public static string Display(string? clientInfoName)
    {
        if (string.IsNullOrWhiteSpace(clientInfoName))
        {
            return "unknown";
        }

        var n = clientInfoName.Trim().ToLowerInvariant();
        return n switch
        {
            _ when n.Contains("claude-code") || n == "claude code" => "Claude Code",
            _ when n.Contains("claude") => "Claude Desktop",
            _ when n.Contains("opencode") => "OpenCode",
            _ when n.Contains("visual studio code") || n.Contains("vscode") || n.Contains("copilot") => "VS Code / Copilot",
            _ => clientInfoName.Trim(),
        };
    }
}
