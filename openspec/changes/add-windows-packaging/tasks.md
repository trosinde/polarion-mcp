# Tasks

## 1. Manager

- [x] 1.1 `Velopack` 1.2.161 in `Directory.Packages.props`, referenced only by `PolarionMcp.Manager`; `vpk` 1.2.161 in `dotnet-tools.json`
- [x] 1.2 `Program.Main` with `VelopackApp.Build()` and the install/uninstall hooks for "Start with Windows"; `StartupObject`
- [x] 1.3 `Updater` (GitHub releases, prereleases only for prerelease installs, nothing for portable/dev) and tray menu "Check for updates" / "Update to <version> available…" / version; servers asked to exit before applying

## 2. Release path

- [x] 2.1 `build/Build-Release.ps1` and `build/Test-ReleaseSignatures.ps1` from AzDO MCP with this repository's names; tests without `Set=Full`
- [x] 2.2 `.github/workflows/release.yml` with SBOM, Grype gate and SBOM asset (task 3.1 of `add-security-scanning`); trust the development certificate before the build
- [x] 2.3 `.github/workflows/signing-test.yml`; verify on this pull request: signed build passes, the three tamper cases fail and name the file

## 3. Documentation

- [x] 3.1 Installation chapter: download, install, command line, update, portable, uninstall; getting started, MCP clients and README use `%LOCALAPPDATA%\PolarionMcp\current\`

## 4. Release and close

- [x] 4.1 `openspec validate --all --strict`, CI green, pull request, merge
- [x] 4.2 Tag `v0.2.0-rc.1`: release workflow green, all mandatory assets attached
- [ ] 4.3 Owner on Windows: install the setup without UAC, Manager in the tray, server registered at `%LOCALAPPDATA%\PolarionMcp\current\polarion-mcp.exe`, approval works (also closes task 4.4 of `add-tray-manager`)
- [ ] 4.4 Tag `v0.2.0`: signed release; the rc installation offers the update and applies it
- [ ] 4.5 Archive `add-tray-manager` and `add-windows-packaging`
