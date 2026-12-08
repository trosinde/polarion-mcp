# Spec Delta

## MODIFIED Requirements

### Requirement: CI provides the required checks from the start

The workflow `.github/workflows/ci.yml` SHALL contain the jobs `Build and test (Windows)` (on
`windows-latest`) and `OpenSpec validate` (on `ubuntu-latest`), run on push to `main`, on every pull
request and manually, and grant the token only `contents: read`. The build job SHALL restore, build
(Release, warnings as errors) and test `PolarionMcp.sln`, including the fast set of the integration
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

- **WHEN** a pull request deletes or renames `PolarionMcp.sln`
- **THEN** the check `Build and test (Windows)` fails with "PolarionMcp.sln not found"

## ADDED Requirements

### Requirement: Nightly integration workflow

The workflow `.github/workflows/integration.yml` SHALL run the full set of the integration tests on
`windows-latest` every night and on manual start. It SHALL grant the token only `contents: read`,
SHALL NOT be a required check, and SHALL upload the test results.

#### Scenario: Nightly failure

- **WHEN** a test of the full set fails in the nightly run
- **THEN** the run fails, names the failed test as annotation and keeps the test results as an
  artifact

#### Scenario: Manual start

- **WHEN** the owner starts `integration.yml` manually on a branch
- **THEN** the full set runs against that branch
