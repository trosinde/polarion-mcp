# Design

Artboard: `docs/konzept/ui-proposal/Clients.dc.html`, taken over from AzDO MCP (`docs/ui-proposal/ClientsTools.dc.html`,
https://claude.ai/artifact/BD5muYNthi2RCYJVHckm5G). Where the artboard and the AzDO application differ, the application
wins; the artboard here already shows its texts.

Reference code in AzDO-mcp: `ClientSetup.cs`, `ClientsViewModel.cs`, `ClientsView.xaml`, `JsoncEditor.cs`,
`ClientSetupFamilyTests.cs`, `ClientPromptTests.cs`.

## D1 Tool cards instead of client cards

`ClientsViewModel.Tools` holds three `ToolCard`s with a `Cli` and a `Desktop` side (`ClientCard`) and `IsDesktop`;
`Active` is the shown side. `ClientsViewModel.Cards` is the flat list of the five configurable sides. OpenCode Desktop is
a `ClientCard` without `Kind` and without prompt (`IsInfoOnly`); its status mirrors the OpenCode side. `ClientItem` is
replaced by `ClientCard`.

## D2 Client kinds

`McpClientKind` keeps its name and its members and gains `CopilotCli` and `OpenCode` (Windows). `OpenCodeWsl` stays a kind of its own for
entry, prompt and prompt target, but is no card: the OpenCode side switches to it with "Windows | WSL". The Overview and
the detection list the five kinds without `OpenCodeWsl`, because the Manager cannot see the WSL file.

## D3 Paths

`ClientLocations` gets the user profile and `%APPDATA%` as roots and derives all client files from them, so tests use
temporary folders. Claude Code is read from `~/.claude.json` (never written; "Run" uses the `claude` CLI).

## D4 Copilot CLI

Key `mcpServers` in `~/.copilot/mcp-config.json`, entry `{"type":"local","command":…,"args":["--stdio"],"tools":["*"]}`.
When `copilot` is not on PATH the side shows “Copilot CLI (“copilot”) not found on PATH – copy the command or write the
file.”; writing the file works without the CLI.

## D5 OpenCode format

`OpenCodeFormat` is `V1` (servers directly under `mcp`) or `V2` (under `mcp` → `servers`). `mcp.servers` is an object →
`V2`, else `V1`; no file → `V1`. Writing uses the detected level and never moves other servers. Detection finds the entry
on either level; on both the status is "check" with the hint ““polarion” is under “mcp” and under “mcp” → “servers” – keep
one”.

## D6 JSONC editor

Today `ClientSetupService` parses and rewrites the file, which drops comments. The AzDO `JsoncEditor` (317 lines, no
package) changes only the one entry in the text and refuses invalid JSON. It is taken over with its tests. A file that
cannot be parsed shows "File faulty" and is not written.

## D7 Test question and default project

AzDO names its default project in the second question. Polarion MCP has no default project. The question uses the first
visible project of the first connection, in the order of `connections.json`; without one only the first question is
shown. The question is computed on refresh, so the wizard shows it right after the connection was added. It is shown on
the page only; prompts never contain a project name.

## D8 Dialogs

As in AzDO, writing reports "Added" with the file and the backup, or "Not added" with the reason, in a dialog. `IShell`
gains `Info`, `Error` and `PickFolder`; `RecordingShell` records them for tests.

## D9 Status "active" and "Remove"

Owner decision (2026-12-12): one to one as in AzDO. The page shows "set up", "not set up", "check", "File faulty", "copy
to set up" and "uses OpenCode config". The Overview combines the same detection with the registered instances and keeps
"active". An entry is removed in the client itself.
