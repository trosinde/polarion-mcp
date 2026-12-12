# Design

## Context

Corporate Windows machines: no admin rights, possibly AppLocker/WDAC rules for `%LOCALAPPDATA%`.
Two executables (Manager, stdio server) ship together. Same release path as AzDO MCP v2
(`trosinde/AzDO-mcp`, archived change `add-windows-packaging`); this change takes its scripts and
workflows with the names of this repository.

## Decisions

**P1 Velopack 1.2.161.** Installs per user into `%LOCALAPPDATA%\PolarionMcp\current\` and keeps that
path across updates, so MCP client settings never change. PackId `PolarionMcp`, main exe
`PolarionMcp.Manager.exe`, `polarion-mcp.exe` in the same folder; self-contained win-x64,
single-folder. `%LOCALAPPDATA%\PolarionMcp\` is the installer root as `CLAUDE.md` already states;
user data stays in `%LOCALAPPDATA%\PolarionMcpData\`.

**P2 Bootstrap.** `VelopackApp.Build()` first in `Program.Main`: after install → HKCU Run value on;
before uninstall → off. `App.xaml` stays the application definition; `StartupObject` picks `Program`.

**P3 Update source: GitHub releases.** Unlike AzDO MCP (feed from `update.json`, none by default) the
feed is fixed to `https://github.com/trosinde/polarion-mcp`: the repository is public and the concept
names GitHub releases as the update source. `GithubSource` with prereleases only when the installed
version is a prerelease, so testers on `-rc` get the next rc and the final version, and users of a
final version never get an rc.

**P4 Update UI in the tray menu.** The Manager has no footer; the tray menu gets "Check for updates"
or, after a successful check, "Update to <version> available…", plus the current version (disabled
item). Applying asks running servers to exit (existing pipe message, 5 s) and restarts the Manager
with `--tray`. The check at start is silent; errors only show when the user asked.

**P5 Portable.** The plain publish folder zipped (no `Update.exe`); Velopack's own portable zip is
deleted. `UpdateManager.IsInstalled == false` or `IsPortable` → no update offer.

**P6 Tests in the release build.** `dotnet test --solution` without `Set=Full`, as CI; the workflows
trust the development certificate first, because the stdio tests reach the simulator over HTTPS.

**P7 Signing.** Existing certificate `CN=Polarion MCP Manager` from the repository setup (secrets
`SIGNING_PFX_BASE64`, `SIGNING_PFX_PASSWORD`). Self-signed, so the release workflow trusts it on the
runner only before the signature check. Regular releases fail without it; prereleases may be unsigned.

## Risks / Trade-offs

- [AppLocker blocks executables under `%LOCALAPPDATA%`] → portable zip into an allowed folder, or IT
  allows the certificate (thumbprint in `SECURITY.md`).
- [Self-signed certificate: SmartScreen warns] → documented in the installation chapter.
- [GitHub API rate limit for anonymous update checks] → one check per start; failures are silent.
