using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Infrastructure;

namespace PolarionMcp.Core.Audit;

/// <summary>What a write job changed in one work item: the old values as Polarion returned them.</summary>
public sealed class JournalItem
{
    public string Id { get; set; } = "";

    /// <summary>The job created this work item – undo deletes it.</summary>
    public bool Created { get; set; }

    /// <summary>"updated" of the work item right after the job; undo skips the item when it changed since.</summary>
    public string? UpdatedAfter { get; set; }

    /// <summary>Field ID → old attribute value (raw JSON:API value, null = empty).</summary>
    public Dictionary<string, JsonNode?> OldValues { get; set; } = [];

    /// <summary>Field ID → value the job wrote (raw), shown by the undo preview.</summary>
    public Dictionary<string, JsonNode?> NewValues { get; set; } = [];

    /// <summary>Links the job added ("role|project|id") – undo removes them.</summary>
    public List<string> AddedLinks { get; set; } = [];

    /// <summary>Links the job removed ("role|project|id") – undo adds them again.</summary>
    public List<string> RemovedLinks { get; set; } = [];
}

/// <summary>One write job with everything undo needs.</summary>
public sealed class JournalEntry
{
    public string JobId { get; set; } = "";

    public string Tool { get; set; } = "";

    public DateTimeOffset Time { get; set; }

    public string Client { get; set; } = "";

    public string ConnectionId { get; set; } = "";

    public string Connection { get; set; } = "";

    public string Project { get; set; } = "";

    public List<JournalItem> Items { get; set; } = [];

    /// <summary>Set once the job was undone; a second undo is refused.</summary>
    public DateTimeOffset? UndoneAt { get; set; }

    /// <summary>The job that undid this one.</summary>
    public string? UndoJobId { get; set; }
}

/// <summary>
/// Undo data of write jobs (spec write-fields, "Undo"): one DPAPI-encrypted file per job under
/// <c>changes\</c>, because it holds field values – the audit log never does. Kept as long as the log.
/// </summary>
public sealed class WriteJournal(AppPaths paths, ISecretProtector protector, TimeProvider? time = null)
{
    private const string Suffix = ".bin";
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>A new job ID such as "w-20261211-8f3a2c".</summary>
    public string NewJobId()
    {
        var day = _time.GetLocalNow().ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        return $"w-{day}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(3))}";
    }

    public void Save(JournalEntry entry)
    {
        ValidateId(entry.JobId);
        Directory.CreateDirectory(paths.ChangesDirectory);
        var json = JsonSerializer.Serialize(entry, Json.File);
        FileUtil.WriteAllBytesAtomic(FileFor(entry.JobId), protector.Protect(Encoding.UTF8.GetBytes(json)));
        Cleanup();
    }

    /// <summary>Null when the job is unknown or older than the retention.</summary>
    public JournalEntry? Find(string jobId)
    {
        ValidateId(jobId);
        var file = FileFor(jobId);
        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            var json = Encoding.UTF8.GetString(protector.Unprotect(File.ReadAllBytes(file)));
            return JsonSerializer.Deserialize<JournalEntry>(json, Json.File);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            throw new ConfigurationException($"Undo data of {jobId} is not readable (other Windows user or damaged).");
        }
    }

    /// <summary>Deletes undo data older than the audit log retention (30 days).</summary>
    public void Cleanup()
    {
        if (!Directory.Exists(paths.ChangesDirectory))
        {
            return;
        }

        var limit = _time.GetUtcNow() - AuditLog.Retention;
        foreach (var file in Directory.EnumerateFiles(paths.ChangesDirectory, "*" + Suffix))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < limit.UtcDateTime)
                {
                    File.Delete(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another instance deletes it, or it is in use: try again next time.
            }
        }
    }

    private string FileFor(string jobId) => Path.Join(paths.ChangesDirectory, jobId + Suffix);

    private static void ValidateId(string jobId)
    {
        if (jobId.Length is 0 or > 40 || !jobId.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        {
            throw new ConfigurationException($"Invalid job ID “{jobId}”.");
        }
    }
}
