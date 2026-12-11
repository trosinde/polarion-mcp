using System.Text.Json;
using PolarionMcp.Core.Infrastructure;

namespace PolarionMcp.Core.Settings;

/// <summary>Content of settings.json (schema 1, spec server-settings).</summary>
public sealed class ServerSettings
{
    public const int CurrentSchema = 1;
    public const int DefaultResponseBudget = 60_000;
    public const int MinResponseBudget = 10_000;
    public const int MaxResponseBudget = 500_000;

    public int Schema { get; set; } = CurrentSchema;

    public int ResponseBudgetChars { get; set; } = DefaultResponseBudget;

    public const int DefaultWriteLimit = 100;
    public const int MinWriteLimit = 1;
    public const int MaxWriteLimit = 1000;

    /// <summary>Most requirements (or links) one write call may change (spec server-settings, "Write limit").</summary>
    public int WriteLimit { get; set; } = DefaultWriteLimit;
}

/// <summary>
/// Reads settings.json with an mtime cache, so a change applies from the next tool call. A missing
/// file means defaults; an unreadable file or a value out of range uses the default and warns on stderr.
/// </summary>
public sealed class SettingsStore(AppPaths paths, TextWriter? warnings = null)
{
    private readonly object _gate = new();
    private ServerSettings? _cache;
    private DateTime _stamp;

    private DateTime Stamp => File.Exists(paths.SettingsFile) ? File.GetLastWriteTimeUtc(paths.SettingsFile) : DateTime.MinValue;

    public ServerSettings Get()
    {
        lock (_gate)
        {
            var stamp = Stamp;
            if (_cache is not null && stamp == _stamp)
            {
                return _cache;
            }

            _cache = Read();
            _stamp = stamp;
            return _cache;
        }
    }

    public void Save(ServerSettings settings)
    {
        FileUtil.WithMutex($@"Local\PolarionMcp-config-{paths.RootHash}", () =>
        {
            paths.EnsureCreated();
            FileUtil.WriteAllTextAtomic(paths.SettingsFile, JsonSerializer.Serialize(settings, Json.File));
        });
        lock (_gate)
        {
            _cache = null;
        }
    }

    private ServerSettings Read()
    {
        if (!File.Exists(paths.SettingsFile))
        {
            return new ServerSettings();
        }

        ServerSettings s;
        try
        {
            using var fs = new FileStream(paths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            s = JsonSerializer.Deserialize<ServerSettings>(fs, Json.File) ?? new ServerSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Warn($"settings.json is not readable – using defaults ({ex.Message})");
            return new ServerSettings();
        }

        if (s.ResponseBudgetChars is < ServerSettings.MinResponseBudget or > ServerSettings.MaxResponseBudget)
        {
            Warn($"settings.json: responseBudgetChars must be between {ServerSettings.MinResponseBudget} and {ServerSettings.MaxResponseBudget} – using {ServerSettings.DefaultResponseBudget}");
            s.ResponseBudgetChars = ServerSettings.DefaultResponseBudget;
        }

        if (s.WriteLimit is < ServerSettings.MinWriteLimit or > ServerSettings.MaxWriteLimit)
        {
            Warn($"settings.json: writeLimit must be between {ServerSettings.MinWriteLimit} and {ServerSettings.MaxWriteLimit} – using {ServerSettings.DefaultWriteLimit}");
            s.WriteLimit = ServerSettings.DefaultWriteLimit;
        }

        return s;
    }

    private void Warn(string text)
    {
        try
        {
            (warnings ?? Console.Error).WriteLine(text);
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
