# Design: add-docs-and-integration-tests

## Context

- **Test stage 1 exists.** `tests/PolarionMcp.Tests` (207 tests) runs against `FakePolarion`, an
  in-process `HttpMessageHandler` in `TestSupport.cs`, with its own small query parser (`FakeQuery`).
- **Stdio smoke test exists.** `StdioSmokeTests` starts `polarion-mcp.dll` with `dotnet exec`, a
  temporary `POLARIONMCP_DATA` and its own pipe name. It calls only `polarion_list_projects`, which
  needs no token.
- **REST client constraints.** `PolarionClient` accepts only HTTPS (`Connection` refuses other URLs,
  and redirects to HTTP are refused). It trusts the Windows certificate store. It retries once after
  429/503, ends a call after 30 s, and maps a connection failure to "Server unreachable".
- **Tokens.** Tokens are DPAPI only (`SecretProtectors.CreateDefault` throws off Windows). A real
  stdio call that needs a token therefore runs only on Windows.
- **Probe output.** `probe` writes one anonymised file per step, `{status, path, headers, body}`,
  with the path as a template (`/projects/{project}/workitems/{workItem}`).
- **Hard rules (CLAUDE.md).**
  - No new NuGet packages in Core/Server/Manager.Core without asking.
  - No GPL/AGPL.
  - No real URLs, tokens or names anywhere in the repo.
  - The server stays read-only and stateless.
- **Concept.** Simulator in `tests/PolarionSimulator`, no Docker, ASP.NET minimal API. Workflow
  `integration.yml` runs nightly and on demand with 10 000 requirements.

## Goals / Non-Goals

**Goals:**

- Stage 2 and 3 of the concept: contract tests and the simulator with end-to-end tests over stdio.
- The simulator is good enough to try the server by hand and to carry the phase 2 write tests later.
- README and manual skeleton in English, with placeholders only.

**Non-Goals:**

- History (`/revisions`): it is postponed (path C), so it is not simulated.
- Write endpoints (phase 2): `add-write-fields` extends the simulator.
- Screenshots and PDF export of the manual (Changes 4 and 5).
- Replacing `FakePolarion`: stage 1 stays fast and in-process.
- The Manager UI and the pipe to the Manager. The stdio tests run without a Manager; approvals in
  mode Ask are covered by stage 1.

## Decisions

### 1. Two new projects, no new packages

- `tests/PolarionSimulator`:
  - `Microsoft.NET.Sdk.Web`, `net10.0`, uses only the shared framework `Microsoft.AspNetCore.App`;
  - an `Exe` for standalone start;
  - a library entry `SimulatorHost.StartAsync(SimulatorOptions)` that returns base URL, control key
    and a `DisposeAsync`, so tests host it in-process on Kestrel.
- `tests/PolarionMcp.IntegrationTests`:
  - xUnit v3 (already pinned);
  - references the simulator, Core and Server; Server for `polarion-mcp.dll` in the output folder,
    as `StdioSmokeTests` does.

*Alternative:* put the end-to-end tests into `tests/PolarionMcp.Tests`. Rejected:
- the fast/full split is easier per project;
- stage 1 stays runnable without Kestrel.

### 2. Contract schema: a hand-written subset of the Siemens OpenAPI specification

- The file is `tests/fixtures/contract-schema.json` (JSON Schema 2020-12). It has one entry per
  endpoint template (`GET /projects/{project}/workitems` …) with the response bodies for 200 and for
  errors.
- Each entry holds only the members the server reads: `data[].id`, `type`, `attributes.<field>`,
  `relationships`, `links`, `meta.totalCount`, `errors[].status/detail`.
- `additionalProperties` stays open, because Polarion adds members.
- The header names the Polarion version and the date of the specification it was taken from.

The full Siemens specification is not committed: its licence for redistribution is unclear, and its
size would hide what the server actually relies on. A test lists the endpoint templates the server
calls (from `PolarionPaths` and the detection) and fails for one without an entry.

*Alternatives:*
- Download the specification in CI: rejected, because it makes CI depend on an external host.
- Generate the schema from the specification: rejected for now; the subset is small, and a generator
  can follow if it grows.

### 3. In-house schema validator in the test code

- A validator of about 200 lines (`tests/Shared/ContractSchema.cs`), linked into both test projects.
- It supports the keywords the contract schema uses: `type`, `properties`, `required`, `items`,
  `enum`, `$ref` to `$defs`, `anyOf`, `const`.
- An unknown keyword in the schema fails the test, so the validator never silently ignores a rule.

*Alternative:* `JsonSchema.Net` (MIT). It is a new package. Not needed for this subset, and adding it
would be a question for the owner. If the schema grows beyond these keywords, the pull request asks.

### 4. Fixtures in the probe format

- Every example is a file `tests/fixtures/<endpoint-step>[.<case>].json` in the probe's own format
  `{status, path, headers, body}`, with `path` as the endpoint template.
- An anonymised probe file therefore becomes an example by copying it (spec "Probe output becomes an
  example").
- Contract tests do two things:
  1. validate `body` against the entry for `path` and `status`;
  2. serve the examples through a fixture-backed `HttpMessageHandler` to `PolarionClient`, the
     detection and the tools, and check that they read them.
- The first examples are written by hand from the specification. Each is checked against the schema
  like any other.

### 5. Simulator data model and generator

- **Data.** An in-memory model built once per start from `SimulatorOptions.Seed` (default 4711) with
  `System.Random(seed)`:
  - projects, spaces, documents, work item types, link roles, fields with options;
  - work items with standard and custom fields, HTML descriptions and links.
- **IDs.** IDs are stable: `SIMS-1…`, `SIMM-1…`, `SIML-1…`, `SIMH-1…`.
- **Planted cases.** Fixed positions hold the cases the tests name: a cycle, a cross-project link
  into `SIM_HIDDEN`, and a link to a deleted item.
- **Query subset.** A shared Lucene subset (`type:(…)`, `id:(…)`, `status:…`, `updated:[a TO b]`,
  `linkedWorkItems:…`, `AND`, `OR`, `NOT`, parentheses) is implemented once in the simulator. Any
  other query answers 400 with a JSON:API error, as Polarion does for a syntax error.
  `FakePolarion.FakeQuery` stays as it is; merging the two is not worth the churn now.
- **Size.** `SIM_LARGE` is generated lazily on first access, so the fast set does not pay for
  10 000 items.

### 6. Variants and tokens

- **Variants.** They are fixed per simulator start (`SimulatorOptions.Variants`), because the server
  detects capabilities at start: a variant change during a run would test nothing real. Each test
  class that needs a variant starts its own simulator (start takes well under a second).
- **Tokens.** The fixed tokens are `sim-token-read` (all projects) and `sim-token-restricted` (not
  `SIM_HIDDEN`). They are not secrets. The token scan still treats them as secrets, to prove they
  never leak.

### 7. Faults through `/_sim`

- **Endpoints.**
  - `POST /_sim/faults`: `{pathPattern, count, status?, retryAfter?, delayMs?, drop?}`.
  - `DELETE /_sim/faults`.
  - `GET /_sim/requests`.
  - `DELETE /_sim/requests`.
- **Control key.** Every call needs the header `X-Sim-Control-Key`.
- **Matching.** Faults are matched in the order they were set, before routing.
- **Effects.**
  - A drop calls `HttpContext.Abort()`.
  - A delay waits with the request's cancellation token, so an aborted client frees the slot.
- **Request log.** It stores method, path and query only.
- The control endpoint is outside `/rest/v1`, so the server can never reach it through a REST path.

### 8. HTTPS with the development certificate

- Kestrel uses the ASP.NET Core development certificate, so `PolarionClient` and the server need no
  change and no test-only trust switch.
- **CI.** Both workflows run `dotnet dev-certs https --trust` before the tests.
- **Locally.** A developer runs it once; on Windows it adds the certificate to the CurrentUser root
  store after a user-level dialog, with no admin rights.
- **Detection of trust.** The integration tests make one HTTPS request to the simulator with the
  default handler. If it fails with a certificate error, they skip with the message in the spec.

*Alternative:* an environment variable that makes the server trust one extra certificate. Rejected:
it would put a test-only trust bypass into the shipped server.

### 9. Running the server in the tests

- Each test gets a temporary data folder with:
  - `connections.json`: one connection `SIM` to the simulator base URL;
  - `secrets/SIM.bin`: the token, DPAPI-encrypted for the current user, written with
    `DpapiSecretProtector`;
  - `permissions.json`: all tools Allowed.
- **Process.** The server runs as `dotnet exec polarion-mcp.dll --stdio` with `POLARIONMCP_DATA` and
  a unique `POLARIONMCP_PIPE`.
- **Client.** A small JSON-RPC client in the test code reads stdout line by line. It fails on any
  non-JSON line and collects stderr. It reuses the pattern of `StdioSmokeTests`, moved into
  `tests/Shared/StdioClient.cs` and used by both projects.
- **Detection before the run.** The test first runs `polarion-mcp connection test SIM` as a process.
  That runs the capability detection and the type pass synchronously and stores the results. The
  stdio server then starts with a known state instead of racing its background detection.

### 10. Fast set and full set

- **Trait.** Tests of the full set carry `[Trait("Set", "Full")]`.
- **ci.yml.** The `Test` step runs, in addition to the unit tests,
  `dotnet run --project tests/PolarionMcp.IntegrationTests -c Release --no-build -- -trait- "Set=Full"`.
  The check name stays `Build and test (Windows)`, so the ruleset does not change.
- **integration.yml.** Triggers are `schedule` (03:17 UTC) and `workflow_dispatch`. Its single job
  `Integration (Windows)` runs everything and uploads the TRX files, with failure annotations as in
  `ci.yml`.
- **Budget.** The fast set must stay under 5 minutes on `windows-latest`; the pull request reports
  the measured time.

### 11. Documentation

- **README.** Rewritten after the pattern the concept names, with the sections of the spec. The
  quick start shows `connection add`, `project types` and the client configuration for Claude Code.
- **Manual.** `docs/manual/README.md` plus `01-introduction.md` … `10-data-and-privacy.md`.
  - Chapters that need the Manager carry headings and the placeholder line from the spec.
  - Command-line content moves from `docs/developer.md` into the manual where it is user-facing.
  - `developer.md` keeps the build, test, simulator and probe parts and links the manual.
- **CLAUDE.md.** The commands section gets the simulator and integration test commands.

## Risks / Trade-offs

- **The hand-written schema can drift from the real specification.**
  - Mitigation: the header names the version, and stage 4 examples from the company instance are
    checked against it.
  - A mismatch there means updating the schema, not the examples.
- **`dotnet dev-certs https --trust` on `windows-latest`.** It may need a non-interactive path on
  the runner.
  - Mitigation: `dotnet dev-certs https` plus an import into `LocalMachine\Root` (the runner is
    admin), in `build/Trust-DevCertificate.ps1`.
  - This affects only CI, never users or developers.
  - A skipped stdio test fails the CI job (`build/Assert-NoSkippedTests.ps1`), so a broken trust
    cannot pass as green.
- **Simulator answers differ from real Polarion in details the specification does not state.**
  Examples: error body texts, the exact `totalCount` with `query`, and paging limits.
  - Mitigation: the simulator follows the specification where it is explicit and `FakePolarion`
    where it is not.
  - Uncertain points are listed in `docs/developer.md` next to the probe assumptions.
- **CI time.** Ten-plus server processes per run add time.
  - Mitigation: the fast set shares one simulator per variant.
  - The full set runs only at night.
  - Measured: each stdio test starts its own simulator and server, and the fast set still takes
    17 s on `windows-latest`, so the simulator is not shared.
- **Delay of 35 s in the full set.** The server ends the call at 30 s; the simulator must free the
  request. Covered by the cancellation in Decision 7.
- **Production fixes found by the tests.** These may touch the server. Each fix is named in the pull
  request and covered by a stage 1 test, so the change stays reviewable.

## Production fixes found by the tests

Each fix has a stage 1 test.

| Found by | Fix | Stage 1 test |
|---|---|---|
| Contract (stage 2) | `getFieldsMetadata` answers a map of field ID to label and type under `data.attributes` and `data.relationships`; the field list read a list of fields | `Fields_from_metadata_in_the_shape_of_the_specification` |
| Contract (stage 2) | The REST API has no list of spaces; the document list reads `/projects/{id}/documents` and falls back to the default space on 404 or 400. The probe covers the new endpoint (spec delta capability-detection) | `Documents_of_every_space_come_from_the_project_document_list`, `Default_space_when_the_project_document_list_answers_404` |
| End to end (stage 3) | A 401 at server start replaced the last good detection, and every tool answered "Polarion REST API not available on this server". The good result now stays, the connection turns red, and the tools report Polarion's 401; without any good result the tool names the detection error | `Token_expired_after_a_good_detection_keeps_the_result_and_marks_the_connection_red`, `Call_without_a_good_detection_names_the_detection_error` |
