# Proposal

## Why

The owner wants static security analysis (SAST) in the pipeline of every MCP server and dependency analysis (SCA) as
the final check before a release. He also wants to load the SBOM of every release into a self-hosted
Dependency-Track, so every release has to carry one. Today the pipelines build, test, check licences and sign, but
nothing looks for vulnerable code patterns or known vulnerabilities in NuGet dependencies.

## What Changes

- New workflow `.github/workflows/security.yml` with two jobs, on push to `main`, pull requests, weekly and on demand:
  - `CodeQL (C#)`: GitHub CodeQL code scanning, `build-mode: none`, query suite `security-and-quality`. Results appear
    under Security › Code scanning and as annotations on pull requests.
  - `SCA (dependencies)`: CycloneDX SBOM of the shipped projects (`build/sbom.slnf`), Grype scan of the SBOM, fails on
    vulnerabilities of severity high or critical, SBOM uploaded as artifact `sbom`.
- New file `build/sbom.slnf`: solution filter with the shipped executables; their project references are followed.
- No release workflow exists yet. The release part (SBOM of the release build, scan as last gate, SBOM as release
  asset `PolarionMcp-<version>-sbom.cdx.json` in `SHA256SUMS.txt`) is a task for the coming packaging change; this
  change records it as an open task.

Out of scope: making the new checks required in the ruleset (repository setting; the owner may add `CodeQL (C#)` and
`SCA (dependencies)` later), uploading SBOMs to Dependency-Track, licence checks (unchanged),
scanning the .NET runtime bundled by the self-contained publish, secret scanning and Dependabot alerts (repository
settings), NuGet package changes.

## Capabilities

### New Capabilities

- `security-scanning`: static analysis and dependency scan with SBOM; the release gate is added by the packaging
  change.

### Modified Capabilities

None.

## Impact

- New: `.github/workflows/security.yml`, `build/sbom.slnf`.
- No release workflow yet; the packaging change adds the release gate (task 3.1).
- Third-party actions: `github/codeql-action` (GitHub), `anchore/scan-action` (Grype). .NET tool `CycloneDX` (Apache-2.0)
  is installed in the workflow only, not referenced by any project.
- No change to `ci.yml`, the ruleset or the product.
