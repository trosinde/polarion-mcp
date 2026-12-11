using System.IO;
using Velopack;
using Velopack.Sources;

namespace PolarionMcp.Manager;

/// <summary>
/// Updates from the GitHub releases of trosinde/polarion-mcp (spec packaging, "Updates"). Only the copy that
/// the setup installed updates itself; the portable zip and development builds never do.
/// </summary>
public sealed class Updater
{
    public const string Repository = "https://github.com/trosinde/polarion-mcp";

    private readonly UpdateManager? _manager;
    private UpdateInfo? _pending;

    public Updater()
    {
        try
        {
            // A prerelease installation also follows prereleases, so a release candidate can be updated.
            var prerelease = CurrentVersion.Contains('-', StringComparison.Ordinal);
            var manager = new UpdateManager(new GithubSource(Repository, null, prerelease));
            _manager = manager.IsInstalled && !manager.IsPortable ? manager : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Velopack could not locate its install: behave like a development build.
            _manager = null;
        }
    }

    /// <summary>False for the portable zip and development builds: no update offer at all.</summary>
    public bool IsInstalled => _manager is not null;

    /// <summary>The version of this build, e.g. 0.2.0 or 0.2.0-rc.1.</summary>
    public static string CurrentVersion
    {
        get
        {
            var info = typeof(Updater).Assembly
                .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                .FirstOrDefault()?.InformationalVersion ?? "0.0.0";
            var plus = info.IndexOf('+', StringComparison.Ordinal);
            return plus < 0 ? info : info[..plus];
        }
    }

    /// <summary>The newer version, or null when this one is current.</summary>
    public string? Available => _pending?.TargetFullRelease.Version.ToString();

    public async Task<string?> CheckAsync()
    {
        if (_manager is null)
        {
            return null;
        }

        _pending = await _manager.CheckForUpdatesAsync().ConfigureAwait(false);
        return Available;
    }

    /// <summary>Downloads the pending update, then swaps the files and restarts the Manager in the tray.</summary>
    public async Task ApplyAsync()
    {
        if (_manager is null || _pending is null)
        {
            return;
        }

        await _manager.DownloadUpdatesAsync(_pending).ConfigureAwait(false);
        _manager.ApplyUpdatesAndRestart(_pending.TargetFullRelease, ["--tray"]);
    }
}
