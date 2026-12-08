# Tasks: add-core-and-adapter

## 1. Solution and CI

- [x] 1.1 Install .NET 10 SDK per user on the dev machine; create `PolarionMcp.sln`, `src/PolarionMcp.Core`, `src/PolarionMcp.Server` (AssemblyName `polarion-mcp`), `src/PolarionMcp.Manager.Core`, `tests/PolarionMcp.Tests` (xUnit v3); pin the three packages in `Directory.Packages.props`. Verify: `dotnet build PolarionMcp.sln -c Release` without warnings; `dotnet run --project tests/PolarionMcp.Tests` runs.
- [x] 1.2 Replace the placeholder in `ci.yml` with restore, build, test, failed-test annotations and the "PolarionMcp.sln not found" check. Verify: both checks green on this change's pull request; scenario "Pull request with a failing test" checked once on a throwaway branch (draft PR #5: check failed, failed tests annotated, merge blocked).

## 2. Connections and secrets

- [x] 2.1 Data folder (`POLARIONMCP_DATA` override), `connections.json` schema 1, atomic writes, cross-process mutex. Verify: `ConnectionStoreTests` (short name rules, duplicate, HTTPS only, interrupted write keeps old file).
- [x] 2.2 `ISecretProtector` with DPAPI implementation and test fake; `SecretScrubber`. Verify: `SecretStorageTests` scans the data folder for the token; `SecretScrubberTests` (token, header, blob).
- [x] 2.3 Expiry status green/yellow/red/grey incl. 401 → red. Verify: `ExpiryStatusTests`.
- [x] 2.4 `connection add|set-token|remove|list|test`, token from stdin only, test before save. Verify: `ConnectionCommandTests` (token argument rejected, 401 saves nothing, list shows no token).

## 3. Polarion adapter

- [x] 3.1 `PolarionClient`: base URL `/rest/v1`, bearer auth, HTTPS only, no redirect to HTTP, JSON:API paging with limit. Verify: `PolarionClientTests` with recorded fake responses.
- [x] 3.2 Load limits (4 parallel, 30 s, one retry on 429/503 with `Retry-After`) and error mapping. Verify: `PolarionClientLimitTests`, `PolarionClientErrorTests`.
- [x] 3.3 GET-only guard for read code and detection. Verify: `ReadOnlyGuardTests` (every recorded request is GET).

## 4. Capability detection and projects

- [x] 4.1 `CapabilityDetector` per design D5, stored detection result, background run at start. Verify: `CapabilityDetectionTests` (all features yes, REST missing, single feature missing).
- [x] 4.2 Project discovery with defaults, settings kept, lost project → "no access". Verify: `ProjectDiscoveryTests`.
- [x] 4.3 `probe` command with anonymised output. Verify: `ProbeCommandTests` (output contains no fake project name, user, URL or text; only GET).

## 5. Permissions and tool runtime

- [x] 5.1 `ToolCatalog` with groups and all phase 1 tools (handlers only for System tools). Verify: `ToolCatalogTests`.
- [x] 5.2 Permission file, hierarchy, defaults, System not configurable, effective mode. Verify: `PermissionTests` (one test per spec scenario).
- [x] 5.3 Guardrail pipeline (design D2) incl. "Tool blocked", "No access to …", "Not supported by …". Verify: `ToolPipelineTests`.

## 6. MCP server

- [x] 6.1 Stdio host with the MCP SDK, usage/exit code 2, stderr-only diagnostics. Verify: `ServerProtocolTests` (initialize, tools/list over in-memory streams; stdout only JSON-RPC).
- [x] 6.2 Project selection incl. `CONNECTION/PROJECT`, schema enum, server instructions. Verify: `ProjectSelectionTests`, `ServerInstructionsTests`.
- [x] 6.3 `polarion_list_projects` and `polarion_ping`. Verify: `SystemToolTests` (no token, no URL in results).
- [x] 6.4 Reload by mtime and `notifications/tools/list_changed`. Verify: `ConfigReloadTests` (connection added between two calls).

## 7. Approval flow and audit log

- [x] 7.1 Pipe protocol, `ManagerHost` in Manager.Core, server client with reconnect, approval request/timeout/Manager not running, registration, pause/resume/reload. Verify: `ApprovalFlowTests` answering through `ManagerHost.RespondAsync`; Windows-only `PipeAclTests` (ACL has only the current SID) in CI.
- [x] 7.2 Audit log JSONL with mutex, no content fields, 30-day retention, CSV export. Verify: `AuditLogTests` (parallel writers, retention, export filter, no title text).

## 8. Integration and documentation

- [x] 8.1 Smoke test: start `polarion-mcp --stdio` with a prepared data folder (`polarion_list_projects` needs no HTTP call, so no fake HTTPS server), send initialize and `polarion_list_projects`; unknown argument → exit 2. Verify: `StdioSmokeTests` in CI; tools/list is covered by `ServerProtocolTests`. Verify: `StdioSmokeTests` in CI.
- [x] 8.2 Update `CLAUDE.md` commands and `docs/developer.md` (build, test, `POLARIONMCP_DATA`, connection command, probe). Verify: review in the pull request.
- [ ] 8.3 Manual: owner runs `connection add` and `probe` against the company instance and hands over the anonymised output. Verify: owner confirms; findings recorded as a note in this change (not blocking the archive).
- [ ] 8.4 `openspec validate --all --strict`, pull request green, merge, archive. Verify: command output; change under `openspec/changes/archive/`.
