using System.Text.Json;
using PolarionMcp.Core.Infrastructure;

namespace PolarionMcp.Core.Settings;

/// <summary>Content of settings.json (spec server-settings). Polarion MCP Manager edits it from Change 4.</summary>
public sealed class ServerSettings
{
    public const int DefaultResponseBudget = 60_000;
    public const int MinResponseBudget = 10_000;
    public const int MaxResponseBudget = 500_000;

    public int Schema { get; set; } = 1;

    /// <summary>Maximum characters of one tool answer.</summary>
    public int ResponseBudgetChars { get; set; } = DefaultResponseBudget;
}

/// <summary>
/// Reads settings.json with an mtime cache, so a changed value applies from the next tool call.
/// A missing file means defaults; an unreadable file or a value out of range falls back to the
/// default and writes one warning per file version to stderr.
/// </summary>
public sealed class SettingsStore(AppPaths paths, TextWriter? warnings = null)
{
    private readonly object _gate = new();
    private readonly TextWriter _warnings = warnings ?? Console.Error;
    private ServerSettings? _cache;
    private (DateTime Time, long Length) _stamp;

    public ServerSettings Get()
    {
        lock (_gate)
        {
            var info = new FileInfo(paths.SettingsFile);
            var stamp = info.Exists ? (info.LastWriteTimeUtc, info.Length) : (DateTime.MinValue, -1L);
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
            Directory.CreateDirectory(paths.Root);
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
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            _warnings.WriteLine($"settings.json is not readable – using defaults: {ex.Message}");
            return new ServerSettings();
        }

        if (s.ResponseBudgetChars is < ServerSettings.MinResponseBudget or > ServerSettings.MaxResponseBudget)
        {
            _warnings.WriteLine($"settings.json: responseBudgetChars must be between {ServerSettings.MinResponseBudget} and {ServerSettings.MaxResponseBudget} – using {ServerSettings.DefaultResponseBudget}");
            s.ResponseBudgetChars = ServerSettings.DefaultResponseBudget;
        }

        return s;
    }
}
