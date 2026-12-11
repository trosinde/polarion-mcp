## Why

Polarion MCP was set up on the AzDO MCP frame, but the family has moved on: Outlook MCP and Intranet MCP use a newer
SDK, the `.slnx` solution format, Microsoft.Testing.Platform, stricter analyzers, a Linux job with a licence check, a
coverage gate, a manual built in CI and a `/setup-repository` command. Polarion MCP has none of these yet, while its
repository hardening scripts and signing certificate already exist.

## What Changes

- Build frame: SDK 10.0.403 with Microsoft.Testing.Platform, `PolarionMcp.sln` → `PolarionMcp.slnx`,
  `Directory.Build.props` with the family's analyzer and build settings, `.editorconfig`, `.gitattributes`; fix the
  analyzer findings.
- CI: new job `Core tests (Linux) and licences` (`build/check-licenses.py`), coverage gate Core ≥ 80 %
  (`build/coverage-gate.ps1`), unit tests through `dotnet test`; integration tests, simulator, dev-certificate trust
  and skipped-test check stay; existing check names stay.
- Manual: `build/Build-Manual.ps1` and `build/ManualBuilder` from Intranet MCP, HTML build and artifact `manual-html`
  in CI.
- Repository setup: command `/setup-repository` for a local session; the scripts and `build/signing/PolarionMcp.cer`
  already exist.
- Precondition: finish and archive the open change `improve-user-manual` (task 4.3).

## Capabilities

### New Capabilities
- `build-frame`: build frame, CI checks, coverage gate, manual in CI, unchanged process model.

### Modified Capabilities
- `repository-setup`: adds the local setup command.

## Impact

- Build and CI files, `Directory.*.props`, solution file, test invocation; code only where analyzers require it.
- No behaviour change for users; no new runtime package.

## Out of scope

- Process model: Polarion MCP keeps one server process per client (standard model, decision 0009 in Intranet MCP);
  no stdio bridge.
- Tray manager (`add-tray-manager`) and release, signing and screenshot workflows (`add-windows-packaging`) – steps 4
  and 5 of `docs/konzept/polarion-mcp-konzept.md`, each its own change.
- A new signing certificate.
