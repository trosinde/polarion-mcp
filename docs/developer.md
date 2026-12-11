# Developer guide

How to build, test and try out Polarion MCP from a source checkout. The behaviour is specified under
`openspec/specs/` (after a change is archived) and `openspec/changes/` (work in progress). The user
manual is in [docs/manual](manual/README.md).

## Prerequisites

- .NET 10 SDK (see `global.json`). A per-user install is enough, no admin rights needed.
- Windows for running the server against a real Polarion: tokens are protected with DPAPI.
  Building and the test suite also run on Linux and macOS (DPAPI and pipe-ACL tests are skipped there).

## Build and test

```powershell
dotnet build PolarionMcp.slnx -c Release         # warnings and analyzer findings are errors
dotnet test --solution PolarionMcp.slnx -c Release --filter-not-trait "Set=Full"   # unit tests and fast integration set
dotnet test --project tests/PolarionMcp.Tests -c Release
dotnet test --project tests/PolarionMcp.Tests -c Release --filter-class "*ApprovalFlowTests*"   # a subset
dotnet test --project tests/PolarionMcp.IntegrationTests -c Release --filter-not-trait "Set=Full"   # fast set
dotnet test --project tests/PolarionMcp.IntegrationTests -c Release                                 # full set
openspec validate --all --strict
pwsh build/Build-Manual.ps1                       # user manual as one HTML in artifacts/manual
python3 build/check-licenses.py PolarionMcp.slnx  # no GPL/AGPL dependency (after a restore)
```

`global.json` pins the SDK and selects Microsoft.Testing.Platform as test runner, so `dotnet test`
takes `--solution` or `--project` and the xUnit options (`--filter-class`, `--filter-not-trait`,
`--report-xunit-trx`). The analyzers (`AnalysisLevel` latest-recommended, code style from
`.editorconfig`) run in every build; a needed suppression goes into `.editorconfig` with a reason.

No test needs a real Polarion. The tests come in stages:

| Stage | Where | What |
|---|---|---|
| 1 Unit | `tests/PolarionMcp.Tests` | in-process fake of the REST API (`FakePolarion` in `TestSupport.cs`), a temporary data folder per test |
| 2 Contract | `tests/PolarionMcp.Tests/ContractTests.cs`, `tests/fixtures/` | the server's REST calls against a hand-written schema of the Polarion REST API, and example answers read by the client and every tool |
| 3 End to end | `tests/PolarionMcp.IntegrationTests` | the Polarion simulator, and `polarion-mcp --stdio` called as an AI client calls it |
| 4 Real instance | `probe` | anonymised answers of a real Polarion, copied into `tests/fixtures/` as examples |

The end-to-end tests over stdio need Windows (the token is stored with DPAPI) and a trusted
development certificate (the simulator serves HTTPS on `127.0.0.1`). Once per machine:

```powershell
dotnet dev-certs https --trust
```

Without it the stdio tests are skipped with "Run 'dotnet dev-certs https --trust' once to run the
integration tests"; off Windows they are skipped as well. The simulator tests run everywhere.

The full set (`[Trait("Set", "Full")]`) adds `SIM_LARGE` with 10 000 requirements, every tool in
every variant and an answer after 35 seconds; it takes about a minute more.

CI (`.github/workflows/ci.yml`) has three jobs, the same as the other MCP servers:

- `Build and test (Windows)`: build, the unit tests and the fast set of the integration tests with
  coverage and TRX results, failed tests as annotations, a failure when a stdio test was skipped,
  the coverage gate for `PolarionMcp.Core` (`build/coverage-gate.ps1`) and the manual as HTML
  (artifact `manual-html`).
- `Core tests (Linux) and licences`: build with `EnableWindowsTargeting`, the unit tests on Linux and
  `build/check-licenses.py`, which fails on any GPL or AGPL dependency. The integration tests need
  Windows (DPAPI, development certificate) and run only in the Windows job.
- `OpenSpec validate`.

`Build and test (Windows)` and `OpenSpec validate` are required for a merge.
`.github/workflows/integration.yml` runs the full set every night at 03:17 UTC and on manual start;
it is not a required check.

## Polarion simulator

`tests/PolarionSimulator` is an ASP.NET Core minimal API that answers like the Polarion REST API
with generated data. The integration tests start it in-process; you can also start it on its own:

```powershell
dotnet run --project tests/PolarionSimulator -- --port 8443
dotnet run --project tests/PolarionSimulator -- --port 8443 --variant version=2410 --variant bulkRead=off
```

It prints its URL (`https://127.0.0.1:8443/polarion`), the tokens and the control key. Try the server
against it in a test data folder:

```powershell
$env:POLARIONMCP_DATA = "$env:TEMP\polarion-mcp-sim"
"sim-token-read" | dotnet run --project src/PolarionMcp.Server -- connection add SIM --url https://127.0.0.1:8443/polarion
```

| Item | Values |
|---|---|
| Projects | `SIM_SMALL` (50 requirements), `SIM_MEDIUM` (2 000), `SIM_LARGE` (10 000, built on first use), `SIM_HIDDEN` (20) |
| Tokens | `sim-token-read` (all projects), `sim-token-restricted` (all but `SIM_HIDDEN`) |
| Variants | `version=2410` (no fields metadata), `bulkRead=off`, `documentList=off`, `expiredToken=on` |
| Options | `--port` (default: a free port), `--seed` (default 4711, same seed same data), `--control-key` |
| Control | `/_sim/faults` (status, `Retry-After`, delay, dropped connection), `/_sim/requests` (request log without the token), header `X-Sim-Control-Key` |

The data has planted cases: a link cycle `SIMS-1` → `SIMS-2` → `SIMS-3` → `SIMS-1`, a link into
`SIM_HIDDEN`, a link to the deleted `SIMS-999` and a link into `SIM_MEDIUM`.

## Manual screenshots

The screenshots in `docs/manual/images/` are SVG files drawn from real runs of `polarion-mcp`
against the simulator: command-line output as a terminal window, MCP tool calls and results as a
neutral chat view. Simulator names are replaced by the manual's placeholders (`SIM_SMALL` → `PROJ-X`,
`SIMS-5` → `PX-5`, the simulator URL → `https://polarion.example.local/polarion`), and values that
change from run to run (durations, dates) are fixed. The mapping and the list of values that must
never appear in the manual are in `tests/Shared/ManualPlaceholders.cs`.

Regenerate all of them (Windows, development certificate trusted):

```powershell
$env:POLARIONMCP_WRITE_SCREENSHOTS = "1"
dotnet test --project tests/PolarionMcp.IntegrationTests -c Release --filter-class "*ManualScreenshots"
Remove-Item Env:POLARIONMCP_WRITE_SCREENSHOTS
```

Without the variable the same test compares instead of writing, and fails with the names of stale
screenshots. It belongs to the full set (`Set=Full`), so the nightly integration run catches output
changes that were not followed by a regeneration. The questions and AI answers in the chat views are
fixed texts in `ManualScreenshots.cs`; only the tool calls and results come from the run.

The Manager screenshots (`manager-*.png`) are rendered from the real WPF windows with example data
by `tests/PolarionMcp.ManagerTests` (Windows only). CI runs them with `POLARIONMCP_WRITE_SCREENSHOTS=1`
and uploads the PNGs as the artifact `manager-screenshots`; when a view changes, copy them from there
into `docs/manual/images/`. Locally:

```powershell
$env:POLARIONMCP_WRITE_SCREENSHOTS = "1"
dotnet run --project tests/PolarionMcp.ManagerTests -c Release
Remove-Item Env:POLARIONMCP_WRITE_SCREENSHOTS
```

`DocumentationTests` check that every image a chapter references exists, that every image is
referenced, that each has alternative text, that each chat view is followed by its illustration
caption, and that no chapter or image contains simulator names, local addresses, tokens or local
paths.

## Data folder

All user data lives in `%LOCALAPPDATA%\PolarionMcpData\`:

| File | Content |
|---|---|
| `connections.json` | connections, detection results, project settings (no tokens) |
| `permissions.json` | permission modes per group, tool, connection and project |
| `settings.json` | server settings such as the response budget (optional; missing means defaults) |
| `secrets\<id>.bin` | the token of a connection, DPAPI-encrypted (CurrentUser) |
| `logs\audit-<date>.jsonl` | audit log, metadata only, kept 30 days |

Set `POLARIONMCP_DATA` to another folder to keep a test setup apart from your real one:

```powershell
$env:POLARIONMCP_DATA = "$env:TEMP\polarion-mcp-try"
```

`POLARIONMCP_PIPE` overrides the name of the pipe to Polarion MCP Manager (tests only).

## Connections

The token is read from stdin – typed without echo, or piped – and never passed as an argument.
`add` and `set-token` first test the token against the server and save nothing if it fails.

```powershell
dotnet run --project src/PolarionMcp.Server -- connection add POLARION --url https://polarion.example.local/polarion --expires 2027-02-01
dotnet run --project src/PolarionMcp.Server -- connection list
dotnet run --project src/PolarionMcp.Server -- connection test POLARION
dotnet run --project src/PolarionMcp.Server -- connection set-token POLARION
dotnet run --project src/PolarionMcp.Server -- connection remove POLARION
```

`add`, `test` and `set-token` also read the work item types and link roles of every readable
project and propose the requirement types (see below). The server refreshes them in the background
at start for projects whose types are missing or older than 24 hours.

## Requirement types

The tools return only requirements: work items whose type is a requirement type of the project.
The detection proposes them automatically – a type whose ID or name, split into words at camelCase,
`_`, `-` and spaces, has the word `req` or a word starting with `requirement` (`sysReq`,
`softwareRequirement`, "System Requirement"; not `changeRequest`). Check and correct the mapping
per project:

```powershell
dotnet run --project src/PolarionMcp.Server -- project types POLARION/PROJ-X                  # show
dotnet run --project src/PolarionMcp.Server -- project types POLARION/PROJ-X --set spec,sysReq # manual
dotnet run --project src/PolarionMcp.Server -- project types POLARION/PROJ-X --auto            # back to automatic
```

A manual mapping is never overwritten by the detection. Running servers notice the change and send
`notifications/tools/list_changed`.

## Tools

| Tool | Group | What it returns |
|---|---|---|
| `polarion_list_projects`, `polarion_ping` | System | connections, projects, rights, detected features |
| `polarion_list_documents` | Read structure | documents (space, ID, title); only where "document list" is detected |
| `polarion_list_fields` | Read structure | fields of a requirement type, its requirement types and link roles; source "fields metadata" (Polarion 2512+) or "sample of N requirements" |
| `polarion_list_requirement_ids` | Read requirements | only IDs plus total, paged with `nextCursor`; filters `type`, `status`, `query`, `changedSince`, `document` |
| `polarion_get_requirements` | Read requirements | up to 200 IDs with the chosen fields (default title, type, status, updated; `all`); rich text as plain text |
| `polarion_get_links` | Read requirements | linked work items with role, direction, ID, type and title; targets without read access are left out and counted in `notes` |

`polarion_get_history` is not offered: the REST API has no history yet.

Every answer is compact JSON with `summary`, `total`, `more` and the items, without empty fields,
and stays within the response budget. List tools continue with `nextCursor`, package tools return
the IDs that did not fit in `remainingIds`. The budget is set in `settings.json`:

```json
{ "schema": 1, "responseBudgetChars": 60000 }
```

Allowed are 10 000 to 500 000 characters; other values and unreadable files fall back to 60 000
with a warning on stderr. A change applies from the next tool call.

## Probe

`probe` sends a fixed set of GET requests (no writes) and prints one line per endpoint with status,
duration and what the result decides. With `--out` it writes the answers anonymised (IDs, names,
texts, URLs and dates replaced) so they can be shared to adjust the detection:

```powershell
dotnet run --project src/PolarionMcp.Server -- probe POLARION --out probe-results
```

Check the files before you share them.

Some REST paths are assumptions from the Siemens docs until the probe confirms them at a real
instance: incoming links (`linkedWorkItems:<ID>` query), link roles (options of `linkedWorkItems`),
fields metadata (project and global path, answered as a map of field ID to label and type), the
document list of a project (`/projects/{id}/documents`; there is no list of spaces) and document
parts. Each has a fallback or turns the feature off; a wrong path hides a tool or parameter but never
breaks other tools.

The simulator and the contract schema (`tests/fixtures/contract-schema.json`) follow the Siemens
OpenAPI specification where it is explicit. Where it is not, they follow `FakePolarion`, and these
points are unconfirmed until a probe of a real instance:

- error texts in `errors[].detail`;
- `meta.totalCount` together with `query`;
- paging limits: the simulator cuts pages above 1 000 items silently. The page size detection asks
  for 1 000 projects and counts what comes back, so a silent cap is only seen when the token can
  read more projects than the cap;
- the sort order of lists without `sort`;
- which fields `@basic` contains.

## Running the server

MCP clients start the server themselves:

```powershell
dotnet run --project src/PolarionMcp.Server -- --stdio
```

stdout belongs to the MCP protocol; all diagnostics go to stderr. Without Polarion MCP Manager,
calls whose permission is "Ask" are refused ("Polarion MCP Manager not running – approval not
possible"); "Allowed" calls work.

## Running the Manager

```powershell
$env:POLARIONMCP_DATA = "$env:TEMP\polarion-mcp-try"   # optional: keep a test setup apart
dotnet run --project src/PolarionMcp.Manager
```

One Manager runs per Windows user (mutex `Local\PolarionMcp.Manager.<SID>`); starting it again brings
the running one to the front. `--tray` starts it without the main window. The view logic lives in
`PolarionMcp.Manager.Core` and is tested on Linux (`ManagerViewModelTests`); the WPF project only
binds it. `build/Publish-Portable.ps1` builds the portable folder that CI uploads.

## Release

A tag `v<x.y.z>` (or `v<x.y.z>-rc.<n>`) on `main` starts `.github/workflows/release.yml`: it runs
`build/Build-Release.ps1` on Windows (tests without `Set=Full`, self-contained publish, manual PDF,
signing, portable zip, Velopack setup and update files, signature check, `SHA256SUMS.txt`), scans the
SBOM with Grype and creates the GitHub release. Regular releases need the signing secrets; release
candidates may be unsigned and are marked as prerelease. The installed Manager updates itself from
these releases (spec `packaging`).

```powershell
git tag v0.2.0-rc.1; git push origin v0.2.0-rc.1           # release candidate
./build/Build-Release.ps1 -Version 0.2.0-rc.1 -SkipTests   # same build locally (Windows, unsigned)
```

`signing-test.yml` checks the signed path with throwaway certificates on pull requests that touch it.

## Layout

| Path | What |
|---|---|
| `src/PolarionMcp.Core` | connections, secrets, REST client, detection, permissions, settings, tools, audit log |
| `src/PolarionMcp.Server` | `polarion-mcp` executable: stdio host, `connection`, `project` and `probe` commands |
| `src/PolarionMcp.Manager.Core` | Manager logic without WPF: pipe host, view models, client setup (testable on Linux) |
| `src/PolarionMcp.Manager` | `PolarionMcp.Manager.exe`, the WPF tray app (Windows; builds on Linux with Windows targeting) |
| `tests/PolarionMcp.Tests` | xUnit v3, run as an executable: unit and contract tests |
| `tests/PolarionMcp.IntegrationTests` | xUnit v3: simulator tests and end-to-end tests over stdio |
| `tests/PolarionMcp.ManagerTests` | xUnit v3, Windows only: renders the Manager windows, single instance, autostart |
| `tests/PolarionSimulator` | the Polarion simulator |
| `tests/Shared` | stdio client and contract schema validator, linked into both test projects |
| `tests/fixtures` | contract schema and example answers |
