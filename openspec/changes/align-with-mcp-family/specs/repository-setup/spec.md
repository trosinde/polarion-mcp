## ADDED Requirements

### Requirement: Setup command for a local session
The command `/setup-repository` SHALL exist in `.claude/commands/` like in Intranet MCP and Outlook MCP: it checks
`gh auth` and admin rights, runs `build/Setup-Repository.ps1 -WhatIf`, applies only after the owner's OK and ends
with `build/Test-RepositorySetup.ps1`.

#### Scenario: Audit after the alignment
- **WHEN** the owner runs `/setup-repository` after this change is merged
- **THEN** the dry run lists no change and every audit line reads `OK`

#### Scenario: Missing admin rights
- **WHEN** `gh api repos/trosinde/polarion-mcp --jq .permissions.admin` prints `false`
- **THEN** the command stops before the dry run and says that admin rights are needed

## MODIFIED Requirements

### Requirement: CI provides the required checks from the start

The workflow `.github/workflows/ci.yml` SHALL contain the jobs `Build and test (Windows)` (on
`windows-latest`) and `OpenSpec validate` (on `ubuntu-latest`), run on push to `main`, on every pull
request and manually, and grant the token only `contents: read`. The build job SHALL restore, build
(Release, warnings as errors) and test `PolarionMcp.slnx`, including the fast set of the integration
tests against the Polarion simulator, and fail when a test fails.

#### Scenario: Pull request with a failing test

- **WHEN** a pull request makes a test in `tests/PolarionMcp.Tests` fail
- **THEN** the check `Build and test (Windows)` fails, names the failed test as annotation, and the
  pull request cannot be merged

#### Scenario: Pull request with a failing integration test

- **WHEN** a pull request makes a test of the fast set in `tests/PolarionMcp.IntegrationTests` fail
- **THEN** the check `Build and test (Windows)` fails, names the failed test as annotation, and the
  pull request cannot be merged

#### Scenario: Pull request with an invalid spec

- **WHEN** a pull request contains a change whose spec fails `openspec validate --all --strict`
- **THEN** the check `OpenSpec validate` fails and the pull request cannot be merged

#### Scenario: Pull request without solution

- **WHEN** a pull request deletes or renames `PolarionMcp.slnx`
- **THEN** the check `Build and test (Windows)` fails with "PolarionMcp.slnx not found"
