# build-frame Specification

## Purpose
Build frame shared with the MCP family: SDK and runner pinning, `PolarionMcp.slnx`, analyzer and build settings, the CI checks, the coverage gate and the manual build in CI.

## Requirements

### Requirement: Build frame like the MCP family
The repository SHALL use the build frame of Outlook MCP and Intranet MCP: SDK 10.0.403 with the
Microsoft.Testing.Platform runner in `global.json` and the solution file `PolarionMcp.slnx` instead of `PolarionMcp.sln`.

#### Scenario: Tests through dotnet test
- **WHEN** the owner runs `dotnet test --solution PolarionMcp.slnx -c Release`
- **THEN** all tests run through Microsoft.Testing.Platform and the result matches `dotnet run --project tests/PolarionMcp.Tests`

### Requirement: Analyzer and build settings like the family
`Directory.Build.props` SHALL set `AnalysisLevel` latest-recommended, `EnforceCodeStyleInBuild`, warnings as errors,
`Deterministic`, `EnableWindowsTargeting`, `SatelliteResourceLanguages` en and the local version `0.0.0-dev`;
`.editorconfig` and `.gitattributes` SHALL match the family.

#### Scenario: Analyzer finding breaks the build
- **WHEN** a pull request adds an unused `using`
- **THEN** `Build and test (Windows)` fails with IDE0005

### Requirement: CI checks like the family
`ci.yml` SHALL run the jobs `Build and test (Windows)`, `OpenSpec validate` and `Core tests (Linux) and licences`.
The Linux job SHALL build with `EnableWindowsTargeting`, run the unit tests and `build/check-licenses.py`, which fails
on any GPL or AGPL dependency.

#### Scenario: GPL package added
- **WHEN** a pull request adds a package under GPL
- **THEN** `Core tests (Linux) and licences` fails and names the package

### Requirement: Windows job keeps the integration checks
The Windows job SHALL keep the fast integration set against the simulator, the skipped-test check and the
failed-test annotations.

#### Scenario: Skipped integration test
- **WHEN** an integration test is skipped
- **THEN** `Build and test (Windows)` fails at the skipped-test check

### Requirement: Coverage gate
The Windows job SHALL measure line coverage of `PolarionMcp.Core` with `build/coverage-gate.ps1` and fail below 80 %.

#### Scenario: Coverage drops
- **WHEN** a pull request lowers Core coverage to 79 %
- **THEN** `Build and test (Windows)` fails and prints the measured value

### Requirement: Process model stays
The server SHALL keep the standard model of the family (decision 0009 in Intranet MCP): every client starts its own
`polarion-mcp.exe`, which calls Polarion itself; the tray manager manages connections and permissions and answers
approvals over the pipe. Aligning SHALL NOT introduce a stdio bridge.

#### Scenario: Manager closed
- **WHEN** the manager is not running and a client calls an Allowed read tool
- **THEN** the call still succeeds, as described in the concept

### Requirement: Manual builds in CI
`build/Build-Manual.ps1` and `build/ManualBuilder` SHALL be taken over from Intranet MCP; CI SHALL build
`docs/manual/` to HTML on every push and pull request. The PDF follows with the release workflow of
`add-windows-packaging`.

#### Scenario: Broken link in the manual
- **WHEN** a pull request adds a link to a missing manual chapter
- **THEN** the step "Build manual (HTML)" fails
