# Design

## Context

- The repository is public, .NET 10. The WPF tray app is still to come; `EnableWindowsTargeting` is passed to
  `dotnet restore` already, so it will restore on Linux too. `ci.yml` builds and tests on Windows and Linux.
- Code scanning is free for public repositories; CodeQL default setup is not enabled here, so an advanced setup
  (own workflow) can upload results.
- Other MCP servers of the owner get the same change with the same job names, so the checks look alike everywhere.
- There is no `release.yml` yet; releases come with a later packaging change.

## Goals / Non-Goals

**Goals:**
- SAST on every pull request and push to `main`, and weekly.
- SCA that blocks on high or critical vulnerabilities, in CI and as the last gate of a release.
- A CycloneDX SBOM per release, ready for Dependency-Track.

**Non-Goals:**
- Required status checks (repository setting, owner decision).
- Automatic upload to Dependency-Track.
- Covering the .NET runtime of the self-contained publish (it follows the SDK in `global.json`).

## Decisions

### D1 SAST with GitHub CodeQL, `build-mode: none`

CodeQL for C# with `build-mode: none` reads the sources without compiling, so it runs on `ubuntu-latest` and needs no
Windows build. Query suite `security-and-quality` (security queries plus maintainability findings). Results go to
Security › Code scanning; the job only fails on analysis errors, not on alerts – alerts are triaged there.

Alternatives: Semgrep (good rules, but the C# coverage is shallower and the full rule set needs a Semgrep account –
rejected); SonarQube Cloud (strong, but needs an account, a token secret and a project per repository – rejected for
now, could be added later); CodeQL with `autobuild` or manual build (more precise data flow, but needs a Windows
runner and doubles the CI time – rejected while `none` gives results).

### D2 SBOM with the CycloneDX .NET tool, scoped by `build/sbom.slnf`

`dotnet-CycloneDX` (tool `CycloneDX`, pinned version) reads the restore output (`project.assets.json`) and writes a
CycloneDX JSON SBOM with NuGet package URLs – the format Dependency-Track imports. It runs after `dotnet restore` with
`--disable-package-restore`, so the SBOM shows exactly what was restored. Spec version 1.6: Grype and
Dependency-Track read it; the tool's default 1.7 was not recognised by the Grype version tested. The solution filter
`build/sbom.slnf` lists the shipped projects (today `PolarionMcp.Server` and `PolarionMcp.Manager.Core`; the tray app
is added when it exists); the tool follows their project references. Test projects, fakes and tools do not ship and
are not in the SBOM (the tool's `--exclude-test-projects` only recognises projects with `Microsoft.NET.Test.Sdk` or
`IsTestProject`, which the xUnit v3 projects do not all have).

Alternatives: Syft / `anchore/sbom-action` on the source tree (finds packages from `*.csproj` and assets files, but
mixes test projects in and is less exact for transitive NuGet packages – rejected); the whole solution (test-only
packages in the product SBOM – rejected); `dotnet list package --vulnerable` (no SBOM, NuGet advisories only –
rejected).

### D3 Scan with Grype, fail on high or critical

`anchore/scan-action` runs Grype on the SBOM with `severity-cutoff: high` and `fail-build: true`; the table of
findings is printed in the job log. Grype matches the NuGet package URLs against the GitHub Advisory Database and NVD
and works on Linux and Windows runners, so CI and release use the same action. The action is pinned to a release
(`v7.4.3`), because the moving `v7` tag still installed an older Grype.

Alternatives: OSV-Scanner (good data, but no severity threshold to fail on – rejected); Dependabot alerts (useful
notifications, but a repository setting and not a pipeline gate – may be enabled in addition); Dependency-Track
itself (needs the self-hosted server reachable from the runner – later, as a consumer of the SBOM).

A real high or critical finding is fixed by updating the package in `Directory.Packages.props`. Ignoring a finding is
only allowed with a `.grype.yaml` entry that names the vulnerability and the reason, reviewed in a pull request.

### D4 Release gate follows with packaging

Without a release workflow there is nothing to gate yet. The packaging change SHALL add, after packaging and before
publishing, the same three steps as the other MCP servers: SBOM from the release build (same tool, `build/sbom.slnf`,
version = tag), Grype with the same threshold, SBOM copied as `PolarionMcp-<version>-sbom.cdx.json` into the release
assets, its hash in `SHA256SUMS.txt`, and the SBOM in the list of mandatory assets. The requirement for that lives in
the packaging change, so it is specified together with the release itself.

### D5 Not required yet

The ruleset is not changed. The owner may add `CodeQL (C#)` and `SCA (dependencies)` as required checks later (for
example in `build/RepositoryState.ps1`, where it exists). Until then a red SCA job is visible on the pull request but
does not block the merge; the release gate blocks regardless.

## Risks / Trade-offs

- A new advisory can turn the weekly or a pull request run red without a code change → that is the purpose; fix by a
  package update.
- `build-mode: none` misses some data flow that a full build would show → accepted; revisit with a Windows build if
  results are thin.
- The Grype database is downloaded on every run (about a minute) → accepted.
