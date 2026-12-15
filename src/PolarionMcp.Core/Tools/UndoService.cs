using System.Text.Json;
using System.Text.Json.Nodes;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Core.Tools;

/// <summary>One line of an undo preview: what changes back in which work item.</summary>
public sealed record UndoLine(string Id, string What, string? Now, string? Back);

/// <summary>What undo would do: the lines, and the items it leaves alone with the reason.</summary>
public sealed class UndoPlan
{
    internal UndoPlan(JournalEntry entry, Connection connection, List<UndoLine> lines, List<(string Id, string Reason)> skipped, List<JournalItem> items)
    {
        Entry = entry;
        Connection = connection;
        Lines = lines;
        Skipped = skipped;
        Items = items;
    }

    public JournalEntry Entry { get; }

    public Connection Connection { get; }

    public IReadOnlyList<UndoLine> Lines { get; }

    public IReadOnlyList<(string Id, string Reason)> Skipped { get; }

    internal List<JournalItem> Items { get; }

    public bool HasWork => Items.Count > 0;
}

public sealed record UndoResult(int Undone, IReadOnlyList<(string Id, string Error)> Failed, IReadOnlyList<(string Id, string Reason)> Skipped);

/// <summary>
/// Undo of a write job (spec write-fields, "Undo"; write-links): sets the old field values again and reverses
/// added or removed links – only for work items that did not change since the job. The caller shows the plan
/// and asks the user first; the result goes to the audit log as tool "undo".
/// </summary>
public sealed class UndoService(ConnectionStore store, IPolarionClientFactory clients, WriteJournal journal, AuditLog audit, TimeProvider? time = null)
{
    public const string AuditTool = "undo";

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<UndoPlan> PlanAsync(string jobId, CancellationToken ct)
    {
        var entry = journal.Find(jobId.Trim()) ?? throw new ConfigurationException($"No undo data for job {jobId.Trim()} (unknown, or older than 30 days).");
        if (entry.UndoneAt is { } undone)
        {
            throw new ConfigurationException($"Job {entry.JobId} was undone already ({undone.ToLocalTime():yyyy-MM-dd HH:mm}).");
        }

        var connection = store.Connections.FirstOrDefault(c => c.Id == entry.ConnectionId)
            ?? throw new ConfigurationException($"Connection {entry.Connection} of job {entry.JobId} no longer exists.");
        var client = clients.Create(connection, store.ReadToken(connection));
        var fields = entry.Items.SelectMany(i => i.OldValues.Keys).Distinct(StringComparer.Ordinal).ToList();
        var read = await WorkItemReader.ReadAsync(client, entry.Project, [.. entry.Items.Select(i => i.Id)], null, [.. fields, "updated"],
            connection.Detection?.Offers(Detection.Feature.BulkRead) ?? true, ct).ConfigureAwait(false);

        var lines = new List<UndoLine>();
        var skipped = new List<(string, string)>();
        var items = new List<JournalItem>();
        foreach (var item in entry.Items)
        {
            if (!read.Found.TryGetValue(item.Id, out var current))
            {
                skipped.Add((item.Id, "not found any more"));
                continue;
            }

            if (item.UpdatedAfter is null)
            {
                skipped.Add((item.Id, "state after the job unknown"));
                continue;
            }

            var now = WorkItemReader.FieldValue(current, "updated")?.ToString();
            if (!WriteTools.SameTime(now, item.UpdatedAfter))
            {
                skipped.Add((item.Id, $"changed since the job (updated {now})"));
                continue;
            }

            if (item.Created)
            {
                lines.Add(new UndoLine(item.Id, "delete created requirement", null, null));
            }

            foreach (var (field, old) in item.OldValues)
            {
                lines.Add(new UndoLine(item.Id, field, WriteTools.DisplayText(WriteTools.RawAttribute(current, field)), WriteTools.DisplayText(old)));
            }

            lines.AddRange(item.AddedLinks.Select(l => new UndoLine(item.Id, "remove link " + LinkText(l), null, null)));
            lines.AddRange(item.RemovedLinks.Select(l => new UndoLine(item.Id, "add link " + LinkText(l), null, null)));
            items.Add(item);
        }

        return new UndoPlan(entry, connection, lines, skipped, items);
    }

    public async Task<UndoResult> ExecuteAsync(UndoPlan plan, string client, CancellationToken ct)
    {
        var entry = plan.Entry;
        var started = _time.GetUtcNow();
        var writer = new PolarionWriter(clients.Create(plan.Connection, store.ReadToken(plan.Connection)),
            (project, kind, accepted) => RightsLearning.Apply(store, plan.Connection.ShortName, project, kind, accepted, _time.GetUtcNow()));
        var undone = new List<string>();
        var failed = new List<(string, string)>();
        foreach (var item in plan.Items)
        {
            try
            {
                if (item.Created)
                {
                    await writer.DeleteWorkItemAsync(entry.Project, item.Id, ct).ConfigureAwait(false);
                }

                if (item.OldValues.Count > 0)
                {
                    var attrs = new JsonObject();
                    foreach (var (field, old) in item.OldValues)
                    {
                        attrs[field] = old?.DeepClone();
                    }

                    await writer.UpdateWorkItemAsync(entry.Project, item.Id, attrs, ct).ConfigureAwait(false);
                }

                foreach (var link in item.AddedLinks)
                {
                    var (role, project, id) = ParseLink(link);
                    await writer.DeleteLinkAsync(entry.Project, item.Id, role, project, id, ct).ConfigureAwait(false);
                }

                foreach (var link in item.RemovedLinks)
                {
                    var (role, project, id) = ParseLink(link);
                    await writer.CreateLinkAsync(entry.Project, item.Id, role, project, id, ct).ConfigureAwait(false);
                }

                undone.Add(item.Id);
            }
            catch (PolarionException ex)
            {
                failed.Add((item.Id, ex.Message));
            }
        }

        if (undone.Count > 0)
        {
            entry.UndoneAt = _time.GetUtcNow();
            journal.Save(entry);
        }

        try
        {
            audit.Append(new AuditRecord
            {
                Time = started,
                Client = client,
                Tool = AuditTool,
                Connection = entry.Connection,
                Project = entry.Project,
                DurationMs = (long)(_time.GetUtcNow() - started).TotalMilliseconds,
                Outcome = failed.Count == 0 ? AuditOutcome.Ok : AuditOutcome.Error,
                Result = failed.Count == 0 ? $"OK: undid {undone.Count}" : $"undid {undone.Count}, {failed.Count} failed",
                IsWrite = true,
                Items = undone.Count,
                JobId = entry.JobId,
                ItemIds = undone,
                FieldIds = [.. plan.Items.SelectMany(i => i.OldValues.Keys).Distinct(StringComparer.Ordinal)],
                ProcessId = Environment.ProcessId,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
        {
            Console.Error.WriteLine($"Audit log not writable: {ex.Message}");
        }

        return new UndoResult(undone.Count, failed, plan.Skipped);
    }

    /// <summary>"role|project|id" as stored in the journal.</summary>
    public static string LinkKey(string role, string project, string id) => $"{role}|{project}|{id}";

    private static (string Role, string Project, string Id) ParseLink(string key)
    {
        var p = key.Split('|');
        return p.Length == 3 ? (p[0], p[1], p[2]) : throw new JsonException($"Invalid link in undo data: {key}");
    }

    private static string LinkText(string key)
    {
        var (role, project, id) = ParseLink(key);
        return $"{project}/{id} ({role})";
    }
}
