# Polarion MCP Manager

MCP server for Siemens Polarion in .NET 10 plus a WPF tray app that manages connections/tokens,
tool permissions and approvals. Windows only. Same foundation as AzDO MCP v2
(`trosinde/AzDO-mcp`): when in doubt, look there first.

Concept (German): `docs/konzept/polarion-mcp-konzept.md`. UI design: `docs/konzept/ui-proposal/`.
Phase 1 reads requirements, phase 2 writes field values.

## Hard rules

- No admin rights, no UAC. Never write outside the user profile
  (`%LOCALAPPDATA%`, `%APPDATA%`, `%USERPROFILE%`, `HKCU`).
- User data lives in `%LOCALAPPDATA%\PolarionMcpData\` – never in the program folder
  (`%LOCALAPPDATA%\PolarionMcp\` is the installer root and is deleted on uninstall).
- Tokens only DPAPI-encrypted (CurrentUser). Never in plain text on disk, in logs, in tool
  results, in client configs, in tests or in commits.
- No real tokens, server URLs, names or customer data in code, tests, docs or commits.
  Use placeholders: `https://polarion.example.local/polarion`, "Max Muster", project `PROJ-X`.
- Only the Polarion REST API (Siemens OpenAPI spec); no SOAP web services.
- Development and tests need no real Polarion: tests use the in-process fake in
  `tests/PolarionMcp.Tests/TestSupport.cs`; end-to-end tests use the simulator in
  `tests/PolarionSimulator`.
- The server is stateless: no cache, no local index.
- Read tools call only read endpoints; only write tools (phase 2) call write endpoints.
- No new NuGet packages in `PolarionMcp.Core`, `PolarionMcp.Server`, `PolarionMcp.Manager.Core`
  without asking the owner. Versions are pinned centrally in `Directory.Packages.props`.
  No dependency under GPL or AGPL.
- stdout of `polarion-mcp.exe` belongs to the MCP transport – diagnostics only to stderr.
- Audit log: metadata only (requirement IDs and field IDs allowed, no field values or texts).
- If a rule here conflicts with a spec under `openspec/`: stop and ask.

## Workflow

Spec-driven with OpenSpec: every change starts with `/opsx:propose`, implementation only after the
owner approved the proposal (`/opsx:apply`), then pull request, then `/opsx:archive`.
`main` accepts only squash-merged pull requests with green checks.

## Layout

| Path | What |
|---|---|
| `src/PolarionMcp.Core` | connections, DPAPI secrets, REST client, tools, audit log (net10.0) |
| `src/PolarionMcp.Server` | `polarion-mcp.exe --stdio`, MCP SDK glue (net10.0) |
| `src/PolarionMcp.Manager.Core` | view models, pipe host, client setup (net10.0, testable) |
| `src/PolarionMcp.Manager` | WPF tray app (net10.0-windows), from Change 4 |
| `tests/PolarionMcp.Tests` | xUnit v3: unit and contract tests |
| `tests/PolarionMcp.IntegrationTests` | xUnit v3: simulator and end-to-end tests over stdio |
| `tests/PolarionSimulator` | ASP.NET minimal API that simulates the Polarion REST API |
| `tests/fixtures` | contract schema and example answers |
| `openspec/` | specs and changes; read before changing behaviour |
| `build/` | repository setup and audit, coverage gate, licence check, manual builder, CI helpers |
| `docs/manual/` | user manual, one file per chapter |
| `docs/konzept/` | concept and UI proposal (German, historical once implemented) |

## Commands

Details in `docs/developer.md`.

```powershell
dotnet build PolarionMcp.slnx -c Release          # warnings and analyzer findings are errors
dotnet test --solution PolarionMcp.slnx -c Release --filter-not-trait "Set=Full"   # unit tests + fast integration set
dotnet test --project tests/PolarionMcp.Tests -c Release   # unit tests only (also on WSL/Linux)
dotnet dev-certs https --trust                     # once, for the stdio integration tests
dotnet run --project tests/PolarionSimulator -- --port 8443   # simulator on its own
openspec validate --all --strict
pwsh build/Build-Manual.ps1                        # manual as HTML in artifacts/manual
pwsh build/Build-Release.ps1 -Version 0.2.0-rc.1 -SkipTests   # setup, portable zip, manual PDF (Windows)
python3 build/check-licenses.py PolarionMcp.slnx   # no GPL/AGPL
$env:POLARIONMCP_DATA = "$env:TEMP\polarion-mcp-try"   # keep a test setup apart from real data
dotnet run --project src/PolarionMcp.Server -- connection add POLARION --url https://polarion.example.local/polarion
dotnet run --project src/PolarionMcp.Server -- project types POLARION/PROJ-X   # requirement type mapping
dotnet run --project src/PolarionMcp.Server -- probe POLARION --out probe-results
pwsh ./build/Test-RepositorySetup.ps1             # audit GitHub settings (read-only)
pwsh ./build/Setup-Repository.ps1 -WhatIf         # show what the setup would change
```

## Conventions

- C# 14, nullable on, warnings are errors, analyzers `latest-recommended` plus code style from
  `.editorconfig` (suppressions only there, with a reason).
- Everything in English: user-facing strings, server messages, docs, code and commits.
- Small thematic commits, English messages.
