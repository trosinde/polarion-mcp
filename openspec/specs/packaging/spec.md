# packaging Specification

## Purpose
Delivers the Manager and `polarion-mcp.exe` for Windows without admin rights: a per-user installer with
updates, a portable ZIP, and the signed release build and workflow that produce them.

## Requirements

### Requirement: Per-user installer without UAC
`PolarionMcp-win-Setup.exe` SHALL install for the current user only into `%LOCALAPPDATA%\PolarionMcp\`,
SHALL NOT trigger a UAC prompt, SHALL create the Start menu entry "Polarion MCP Manager", SHALL turn on
"Start with Windows" and SHALL start the Manager after installation.

#### Scenario: Install as standard user
- **WHEN** a standard user without admin rights runs the setup
- **THEN** the installation completes without UAC prompt and the Manager runs in the tray

### Requirement: Stable executable path
After installation and after every update the server SHALL be at
`%LOCALAPPDATA%\PolarionMcp\current\polarion-mcp.exe`, so MCP client settings never need changing.

#### Scenario: Path survives update
- **WHEN** version 0.2.0 is applied over 0.2.0-rc.1
- **THEN** `%LOCALAPPDATA%\PolarionMcp\current\polarion-mcp.exe --version` reports 0.2.0

### Requirement: Self-contained
Both executables SHALL be self-contained win-x64 builds that need no installed .NET runtime.

#### Scenario: Clean machine
- **WHEN** the setup runs on Windows without any .NET runtime
- **THEN** Manager and server start

### Requirement: Portable package
`PolarionMcp-<version>-portable.zip` SHALL contain the Manager and `polarion-mcp.exe` without
`Update.exe` and SHALL run after unpacking to any user-writable folder. In portable mode the Manager
SHALL register the `polarion-mcp.exe` next to it and SHALL NOT offer updates.

#### Scenario: Run from a folder
- **WHEN** the zip is unpacked to `%LOCALAPPDATA%\PolarionMcpPortable` and the Manager is started
- **THEN** it runs, and "Check for updates" answers that updates are available only in the installed version

### Requirement: User data separate from program
Uninstall SHALL remove `%LOCALAPPDATA%\PolarionMcp\` and the "Start with Windows" value and SHALL keep
`%LOCALAPPDATA%\PolarionMcpData\`.

#### Scenario: Reinstall keeps connections
- **WHEN** the user uninstalls and installs again
- **THEN** the existing connections, permissions and the activity log are still there

### Requirement: Updates
The installed Manager SHALL check the GitHub releases of `trosinde/polarion-mcp` at start and on request
from the tray menu, SHALL offer a newer version as "Update to <version> available…" and SHALL apply it
only after the user confirms. Before applying, running server instances SHALL be asked to exit. A
prerelease installation SHALL also consider prereleases; a regular installation SHALL NOT.

#### Scenario: Update available
- **WHEN** 0.2.0 is released and 0.2.0-rc.1 is installed
- **THEN** the tray menu shows "Update to 0.2.0 available…", and after confirming the Manager restarts as 0.2.0

#### Scenario: No update offer for a regular installation
- **WHEN** 0.2.0 is installed and 0.3.0-rc.1 is released
- **THEN** "Check for updates" reports 0.2.0 as up to date

### Requirement: Release build
`build/Build-Release.ps1 -Version <x.y.z[-pre]>` SHALL restore, build, run the tests without
`Set=Full`, publish both executables, build the manual PDF, sign with a given certificate, verify the
signatures and write the setup, the Velopack update files, the portable zip, the manual and
`SHA256SUMS.txt`, failing with a non-zero exit code if any step fails.

#### Scenario: Failing test stops the build
- **WHEN** a unit test fails
- **THEN** the script stops before packaging and exits non-zero

### Requirement: Release workflow
A tag `v*.*.*`, or a manual run with an existing tag, SHALL run the release build on Windows, scan the
SBOM of the shipped projects with Grype (failing on high or critical) and create the GitHub release
with the setup, the portable zip, the manual, the Velopack files, the SBOM and `SHA256SUMS.txt`. A
regular release SHALL fail without the signing certificate; a prerelease MAY be unsigned and SHALL be
marked as prerelease.

#### Scenario: Regular release without certificate
- **WHEN** `v0.2.0` is tagged and `SIGNING_PFX_BASE64` is missing
- **THEN** the workflow fails before building

#### Scenario: Tampered executable
- **WHEN** an own executable in the portable zip is unsigned, patched or signed by another certificate
- **THEN** the signature check fails and names the file
