# Proposal: add-docs-and-integration-tests

## Why

Changes 1 and 2 are tested only against the in-process fake `FakePolarion` (test stage 1). Nothing
yet checks that the fake, the REST client and the tools agree with the Polarion REST API as Siemens
specifies it. Nothing yet calls the tools end to end over stdio, the way Claude Code does. Large
projects, variants of the instance and failures under load are also untested. The README still says
"Status: concept", and there is no manual. Change 3 of the concept
(`docs/konzept/polarion-mcp-konzept.md`: "Entwicklung und Test ohne Polarion" and "Dokumentation
und OpenSpec") closes these gaps before the Manager UI (Change 4) builds on the tools.

## What Changes

- **Contract tests (test stage 2):**
  - Example responses (JSON) for every REST endpoint the server calls go in `tests/fixtures/`.
  - Each example is checked against a contract schema. The schema is a subset of the Siemens
    OpenAPI specification, limited to the endpoints and fields the server uses.
  - The REST client and the tools must read each example correctly.
  - Anonymised probe output from the company instance (test stage 4) can later be added as new
    examples without code changes.
- **Polarion simulator (`tests/PolarionSimulator`):**
  - An ASP.NET Core minimal API (shared framework, no Docker, no new NuGet package). It serves the
    read endpoints of phase 1 over HTTPS on `127.0.0.1`.
  - A seeded data generator gives the same data on every run:
    - three projects with 50, 2000 and 10 000 requirements;
    - documents and spaces;
    - standard and project-specific fields and requirement types with project-specific names;
    - links, including cycles and links to deleted work items.
  - **Variants** are set by configuration and test the capability detection: instance before or
    from Polarion 2512 (`getFieldsMetadata` yes/no), bulk read yes/no, document list yes/no, a token
    without access to one project, and an expired token.
  - **Faults on demand:** 401, 403, 404, 429 with `Retry-After`, 503, slow answers and dropped
    connections, per path and for a given number of requests.
  - A test checks every simulator answer against the contract schema, so the simulator cannot drift
    from the REST API.
  - It can also be started on its own (`dotnet run --project tests/PolarionSimulator`) to try the
    server by hand.
- **End-to-end tests (test stage 3), in the new project `tests/PolarionMcp.IntegrationTests`:**
  - Every offered MCP tool is called over stdio of `polarion-mcp.exe`, as Claude Code calls it,
    against the simulator. This covers the detection, the type mapping, the variants and the faults.
  - The required check `Build and test (Windows)` runs the fast set (projects with 50 and 2000
    requirements).
  - The new workflow `integration.yml` runs the full set nightly and on demand: 10 000
    requirements, slow answers up to the 30 s timeout, and every variant.
- **Documentation:**
  - `README.md` is rewritten from the user's view: what the server does, what it needs, quick
    start, the tools, safety (tokens, approvals, audit log), and links.
  - A manual skeleton in `docs/manual/` has one Markdown file per chapter. Screenshots come with the
    Manager in Change 4; PDF export comes with the release workflow in Change 5.
  - `docs/developer.md` describes the test stages, the simulator and how to run the integration
    tests.
- No change to the behaviour of the server, the tools or the Manager. Production code changes only
  where a test exposes a mismatch with the REST API; each such fix is named in the pull request.

## Capabilities

### New Capabilities

- `polarion-simulator`: the simulated Polarion REST API for development and tests. It covers the
  endpoints, the seeded test data, the variants, the faults on demand and standalone use.
- `contract-tests`: example responses and the contract schema, and checking the examples and the
  simulator against that schema.
- `integration-tests`: end-to-end tests of all offered tools over stdio against the simulator, with
  a fast set and a full set.
- `user-documentation`: the README from the user's view and the structure of the manual.

### Modified Capabilities

- `repository-setup`: the requirement "CI provides the required checks from the start" also covers
  the fast integration tests. A new requirement adds the nightly workflow `integration.yml`.

## Impact

- **New projects:**
  - `tests/PolarionSimulator`: `Microsoft.NET.Sdk.Web`, references only the shared framework
    `Microsoft.AspNetCore.App`.
  - `tests/PolarionMcp.IntegrationTests`: xUnit v3, already pinned.
  - Both are added to `PolarionMcp.sln`.
- **New files:**
  - `tests/fixtures/` (examples and contract schema);
  - `.github/workflows/integration.yml`;
  - `docs/manual/`.
- **Changed files:**
  - `.github/workflows/ci.yml`: the test step also runs the fast integration tests;
  - `README.md`, `docs/developer.md`, `CLAUDE.md` (commands).
- **Dependencies:** no new NuGet package. The contract schema is checked by a small in-house
  validator in the test code.
- **Certificates:** the simulator uses the ASP.NET Core development certificate.
  - CI trusts that certificate before the tests run.
  - Locally, `dotnet dev-certs https --trust` is needed once per user. It is a user-level dialog and
    needs no admin rights. Without it, the stdio tests are skipped with a note.
  - The server's certificate handling does not change.
- **Platform:** the stdio tests need DPAPI for the token and run on Windows. The simulator and the
  contract tests also run on Linux.
