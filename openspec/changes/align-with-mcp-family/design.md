## Context

Reference for every file: trosinde/outlook-mcp and trosinde/intranet_scrapper-mcp (state 2026-12-11), identical in
frame. Polarion MCP already has the ruleset "main protection", `Setup-Repository.ps1`, `RepositoryState.ps1`,
`Test-RepositorySetup.ps1` and `build/signing/PolarionMcp.cer`.

## Decisions

### P1 Copy, then adapt names
Copy `global.json`, `.editorconfig`, `.gitattributes`, `build/check-licenses.py`, `build/coverage-gate.ps1`,
`build/Build-Manual.ps1`, `build/ManualBuilder` and `.claude/commands/setup-repository.md` from Intranet MCP and
replace product names. No new logic.

### P2 Analyzer findings in their own commit
Findings from `latest-recommended` and code style enforcement are fixed in one separate commit without behaviour
changes. A needed suppression goes into `.editorconfig` with a reason.

### P3 Coverage gate at 80 %, measured first
Core coverage is measured before the gate is switched on. Below 80 % the task stops and asks the owner: add tests or
start lower and raise it later.

### P4 Integration tests unchanged
The Polarion simulator, `Trust-DevCertificate.ps1`, the fast integration set in CI, `integration.yml` and
`Assert-NoSkippedTests.ps1` stay as they are; only the runner invocation moves to Microsoft.Testing.Platform where
needed.

### P5 Manual PDF later
CI builds only HTML. The PDF comes with the release workflow of `add-windows-packaging`.

## Risks / Trade-offs

- Many analyzer findings → separate commit, suppressions only with reason.
- `.slnx` needs SDK ≥ 9.0.200 → SDK 10.0.403 pinned in `global.json`.
- Integration tests on the Linux job need Windows certificates → the Linux job runs unit tests only.
