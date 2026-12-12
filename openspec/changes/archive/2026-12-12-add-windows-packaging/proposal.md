## Why

Server and Manager exist, but the only way to get them is a source build or the CI artifact of a
pull request. Users need a per-user installer with updates, testers need a release they can install,
and the concept's change 5 (`add-windows-packaging`) is the last step of phase 1. The release gate of
`add-security-scanning` (SBOM and Grype in the release) was moved here.

## What Changes

- **Velopack** in `PolarionMcp.Manager` (only there; pinned in `Directory.Packages.props`, `vpk` in
  `dotnet-tools.json`): own `Program.Main`, install hook turns on "Start with Windows", uninstall hook
  removes it.
- **Updates** from the GitHub releases of `trosinde/polarion-mcp`: check at start and from the tray
  menu ("Check for updates", "Update to <version> available…"), apply only after the user confirms;
  running server instances are asked to exit first. A prerelease installation follows prereleases.
  The portable zip and development builds never update.
- **`build/Build-Release.ps1`**: restore, build, tests (without `Set=Full`), self-contained win-x64
  publish of both executables, manual PDF, signing, portable zip, `vpk pack`, signature check,
  `SHA256SUMS.txt`.
- **`build/Test-ReleaseSignatures.ps1`**: Authenticode check of setup, full package and portable zip.
- **`.github/workflows/release.yml`**: tag `v*.*.*` or manual with an existing tag; regular releases
  need the certificate, prereleases (`-rc`) may be unsigned; SBOM, Grype gate (high), SBOM asset;
  GitHub release with all mandatory assets.
- **`.github/workflows/signing-test.yml`**: signed build with throwaway certificates and three tamper
  cases, on pull requests that touch the release path.
- **Docs**: installation chapter, getting started and README describe the setup, updates, portable
  zip and uninstall; paths move to `%LOCALAPPDATA%\PolarionMcp\current\`.

## Capabilities

### New Capabilities

- `packaging`: installer, portable zip, updates, release build and release workflow.

### Modified Capabilities

None.

## Impact

- New package `Velopack` 1.2.161 in `PolarionMcp.Manager` only (MIT); Core, Server and Manager.Core
  stay without new packages.
- New release assets per tag; the first release with packages is `v0.2.0` (after `v0.2.0-rc.1`).
- Not in this change: `screenshots.yml` (the CI step "Manager UI tests" already writes the Manager
  screenshots), Fluent theme, ARM64, MSI/MSIX.
