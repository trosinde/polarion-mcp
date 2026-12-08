# Tasks

## 1. Projects and shared test code

- [x] 1.1 Create `tests/PolarionSimulator` (`Microsoft.NET.Sdk.Web`, net10.0, Exe, no package references) and `tests/PolarionMcp.IntegrationTests` (xUnit v3, references the simulator, Core and Server), and add both to `PolarionMcp.sln` – verify: `dotnet build PolarionMcp.sln -c Release` passes with warnings as errors and `Directory.Packages.props` is unchanged
- [x] 1.2 Move the JSON-RPC stdio client from `StdioSmokeTests` into `tests/Shared/StdioClient.cs` (linked into both test projects). It fails on any non-JSON stdout line and collects stderr – verify: `StdioSmokeTests` pass unchanged on top of it

## 2. Contract schema and examples (stage 2)

- [x] 2.1 Write the validator `tests/Shared/ContractSchema.cs` for the keywords in design Decision 3; an unknown keyword fails – verify: unit tests `ContractSchemaTests` for each keyword, for an unknown keyword, and for error messages that name the JSON path
- [x] 2.2 Write `tests/fixtures/contract-schema.json` with one entry per endpoint template the server calls (200 and error bodies), and a header with the Polarion version and specification date – verify: test `Every_called_endpoint_has_a_schema` enumerates the templates from `PolarionPaths`, the detection and the probe steps (history excluded) and passes
- [x] 2.3 Write examples in probe format `{status, path, headers, body}` for every schema entry, using placeholders only – verify: test `Every_example_matches_the_schema` passes, and a deliberately broken copy fails with file and JSON path
- [x] 2.4 Add a fixture-backed `HttpMessageHandler` that serves the examples to `PolarionClient`, the detection and each read tool – verify: test `Examples_are_read_by_client_and_tools` (one case per endpoint) passes
- [x] 2.5 Make sure a copied probe file is picked up with no code change – verify: test `Probe_output_is_a_valid_example` runs the anonymiser on a recorded body, writes the file into a temporary fixtures folder and validates it

## 3. Polarion simulator

- [x] 3.1 `SimulatorHost.StartAsync(SimulatorOptions)` with Kestrel on `127.0.0.1`, HTTPS with the development certificate, free or given port, control key, and the start line "Polarion simulator listening on https://127.0.0.1:<port>/polarion" – verify: test `Simulator_starts_on_loopback_over_https`
- [x] 3.2 Seeded data generator (design Decision 5): projects `SIM_SMALL`/`SIM_MEDIUM`/`SIM_LARGE` (lazy)/`SIM_HIDDEN`, types, link roles, fields with options, spaces, documents, parts, HTML descriptions, and the planted cycle, cross-project link and deleted target – verify: tests `Same_seed_same_data`, `Project_specific_requirement_types`, `Planted_links_exist`
- [x] 3.3 Read endpoints with sparse fieldsets, paging, `meta.totalCount` and JSON:API errors; 404 for unknown paths, 405 for non-GET below `/rest/v1` – verify: tests for scenarios "Work item list with fields and paging", "Unknown path", "Only GET"
- [x] 3.4 Lucene query subset; other queries answer 400 – verify: test `Query_subset` covers `type`, `id`, `status`, `updated` ranges, `linkedWorkItems`, `AND`/`OR`/`NOT`, parentheses and one unsupported query
- [x] 3.5 Token check with `sim-token-read`, `sim-token-restricted` and the expired-token variant – verify: tests for scenarios "Wrong token" and "Token without access to one project"
- [x] 3.6 Variants `version`, `bulkRead`, `documentList`, `expiredToken` – verify: one test per variant shows only the named difference
- [x] 3.7 Control endpoint `/_sim` with control key, faults (status, `Retry-After`, delay with cancellation, drop), and a request log without `Authorization` – verify: tests for the scenarios "Missing control key", "429 once with Retry-After", "Slow answer" (full set), "Dropped connection" and "Request log"
- [ ] 3.8 Standalone start with `--port`, `--seed`, `--variant`, `--control-key` – verify: manual check: `dotnet run --project tests/PolarionSimulator -- --port 8443`, then `polarion-mcp connection add SIM --url https://127.0.0.1:8443/polarion` with "sim-token-read" in a test data folder lists the simulator projects (Windows)
- [x] 3.9 Check simulator answers against the contract – verify: test `Simulator_answers_follow_the_contract` calls every endpoint in every variant (2xx and errors) and validates the body

## 4. End-to-end tests over stdio (stage 3)

- [x] 4.1 Test fixture: start the simulator per variant; prepare a data folder with the connection, a DPAPI token and all tools Allowed; run `polarion-mcp connection test SIM`; start `--stdio`. Skip off Windows and without a trusted certificate, with the reason from the spec – verify: on Linux the tests report as skipped with the reason; on Windows they run
- [x] 4.2 Every offered tool with a success and an error result – verify: test `Every_listed_tool_is_called` compares the calls made with `tools/list`
- [x] 4.3 Staged reading of `SIM_MEDIUM` (IDs → packages of 200 → links) within the response budget – verify: test `Staged_reading_returns_every_requirement_once`
- [x] 4.4 Variants and types end to end – verify: tests for the scenarios "Instance before Polarion 2512", "Bulk read off", "Document list off", "Requirement types per project", "Restricted token"
- [x] 4.5 Faults end to end – verify: tests for the scenarios "429 once", "503 twice", "Expired token", "Dropped connection"
- [x] 4.6 Token scan and GET-only check after every test class – verify: test `Nothing_secret_nothing_written` scans stdout, stderr, the audit log and the data folder, and reads the simulator request log
- [x] 4.7 Full set with `[Trait("Set", "Full")]`: `SIM_LARGE` with 10 000 IDs via cursor, the 35 s slow answer, every variant – verify: `dotnet run --project tests/PolarionMcp.IntegrationTests -c Release -- -trait "Set=Full"` passes on Windows
  - Green on `windows-latest` in run 48150185771.

## 5. Workflows

- [x] 5.1 `ci.yml`: trust the development certificate, then run the fast set after the unit tests with `-trait- "Set=Full"` and TRX output; the annotations cover both projects; the job name stays `Build and test (Windows)` – verify: the pull request check is green; the pull request reports the measured fast-set time (< 5 min)
  - Measured on `windows-latest`: fast set 17 s (run 48148746736), no test skipped.
- [x] 5.2 `integration.yml`: `schedule` 03:17 UTC and `workflow_dispatch`, `contents: read`, job `Integration (Windows)`, full set, annotations, TRX upload – verify: a manual start on the branch is green, and the run link is given in the pull request
  - A manual start is only possible once the workflow is on `main`; the first run used a temporary push trigger instead: run 48150185771, green, full set 53 s, no test skipped.
- [x] 5.3 Check that `build/Test-RepositorySetup.ps1` still matches (required checks unchanged) – verify: `pwsh ./build/Test-RepositorySetup.ps1` reports no deviation for the required checks
  - Done by comparison: the job names are unchanged, and the required checks in `build/RepositoryState.ps1` and in the live ruleset are both `Build and test (Windows)` and `OpenSpec validate`. `pwsh` was not available to run the script.

## 6. Documentation

- [x] 6.1 Rewrite `README.md` with the sections of the spec "README from the user's view", placeholders only – verify: manual check against the spec's section list; `grep -n "Status: concept" README.md` finds nothing
- [x] 6.2 Create `docs/manual/README.md` and chapters `01`–`10`. Fill in the command-line chapters; give the Manager chapters headings and "Follows with the tray Manager (Change 4)." – verify: manual check, and test `Manual_links_every_chapter` checks that the index links every file
- [x] 6.3 Update `docs/developer.md` (test stages, simulator, integration tests, certificate trust, simulator assumptions next to the probe assumptions, link to the manual) and the commands in `CLAUDE.md` – verify: manual check; every command shown runs as written
- [x] 6.4 Scan docs and fixtures for real data – verify: `git grep -nE "https?://" -- README.md docs/manual tests/fixtures` shows only `polarion.example.local`, `127.0.0.1` and public documentation links

## 7. Close-out

- [x] 7.1 Full check – verify: `dotnet build PolarionMcp.sln -c Release`, both test projects (fast set), and `openspec validate --all --strict` pass; the pull request names any production fix found by the tests, each with its stage 1 test

## Production fixes found by the tests

- Fields metadata read in the shape of the specification (map of field ID to label and type) – stage 1 test `Fields_from_metadata_in_the_shape_of_the_specification`
- Document list from `/projects/{id}/documents` instead of a list of spaces, which the REST API does not have; probe and capability-detection spec delta follow – stage 1 tests `Documents_of_every_space_come_from_the_project_document_list`, `Default_space_when_the_project_document_list_answers_404`
- A 401 at server start keeps the last good detection, so the tools report "401 Token expired or invalid" instead of "REST API not available" – stage 1 tests `Token_expired_after_a_good_detection_keeps_the_result_and_marks_the_connection_red`, `Call_without_a_good_detection_names_the_detection_error`

## Workflow follow-up

- Pull request, squash merge after green checks, then `/opsx:archive add-docs-and-integration-tests`.
- After the first nightly run of `integration.yml`, check its time and adjust the schedule if needed.
