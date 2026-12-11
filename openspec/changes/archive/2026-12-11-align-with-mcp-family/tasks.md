## 0. Before starting

- [x] 0.1 Finish `improve-user-manual` (task 4.3: full checks green in the pull request) and archive it

## 1. Build frame (branch `chore/align-with-mcp-family`)

- [x] 1.1 `global.json`: SDK 10.0.403, `rollForward: latestFeature`, test runner Microsoft.Testing.Platform
- [x] 1.2 `PolarionMcp.sln` → `PolarionMcp.slnx` (`dotnet sln migrate`), update every reference (CI, integration, docs, CLAUDE.md)
- [x] 1.3 `Directory.Build.props` with the family settings, `.editorconfig`, `.gitattributes` (design P1)
- [x] 1.4 Fix analyzer findings in a separate commit without behaviour changes (design P2)

## 2. CI

- [x] 2.1 Unit tests through `dotnet test` with coverage and trx; keep integration tests, skipped-test check and annotations (design P4)
- [x] 2.2 Measure Core coverage; ≥ 80 % → gate on; below → ask the owner (design P3) – measured 90.2 % (2963 of 3284 lines), gate at 80 %
- [x] 2.3 Job `Core tests (Linux) and licences` with `build/check-licenses.py`
- [x] 2.4 `build/Build-Manual.ps1` + `build/ManualBuilder`, step "Build manual (HTML)" and artifact `manual-html`

## 3. Repository setup

- [x] 3.1 Copy `/setup-repository` from Intranet MCP and adapt names
- [x] 3.2 Owner, local Claude Code with `gh`: `/setup-repository` – dry run lists no change, audit all OK – 36 of 36 OK, certificate reused

## 4. Close

- [x] 4.1 `openspec validate --all --strict`, CI green, pull request, owner review
- [x] 4.2 After merge: `openspec archive align-with-mcp-family`
