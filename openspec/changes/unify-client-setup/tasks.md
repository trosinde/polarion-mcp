# Tasks

## 1. Client setup

- [ ] 1.1 Take over the JSONC editor from AzDO MCP with its tests. Verify: `JsoncEditorTests` (comments and other entries kept, invalid JSON refused)
- [ ] 1.2 `ClientLocations` from user profile and `%APPDATA%`, status detection for the five clients, backup name, VS Code workspace file, Claude Code "Run" (D2, D3). Verify: `ClientSetupFamilyTests.Detect_*`, `ClientSetupFamilyTests.Write_*`
- [ ] 1.3 `McpClientKind.CopilotCli`: config path, entry, command, write, detect, CLI lookup (D4). Verify: `ClientSetupFamilyTests.Copilot_cli_*`
- [ ] 1.4 `McpClientKind.OpenCode`: format 1.x/2.x, write into the detected level, entry on both levels, status detail (D5). Verify: `ClientSetupFamilyTests.Opencode_*`
- [ ] 1.5 OpenCode in WSL: path conversion, entry, prompt (D2). Verify: `ClientSetupFamilyTests.Wsl_*`
- [ ] 1.6 Prompts, prompt targets and test question (D7). Verify: `ClientPromptTests` (no token, URL or project name in any prompt or client file)

## 2. Page

- [ ] 2.1 `IShell` with `Info`, `Error` and `PickFolder` (D8). Verify: CI build (Windows), `ClientSetupFamilyTests.Page_*` with `RecordingShell`
- [ ] 2.2 `ToolCard` with CLI/Desktop toggle, `ClientsViewModel.Tools`, OpenCode Desktop side, folded prompt (D1). Verify: `ClientSetupFamilyTests.Page_*`; the existing client tests in `ManagerViewModelTests` are adapted, none is dropped without a replacement
- [ ] 2.3 `ClientsView.xaml` after the artboard with the theme keys of this app. Verify: `ManagerUiTests` render the page in both themes on Windows
- [ ] 2.4 Overview lists the five clients with "active", "set up" or "not set up" (D9). Verify: `ManagerViewModelTests`

## 3. Docs and checks

- [ ] 3.1 Manual chapters 8 and 10, client lists in README and manual. Verify: `DocumentationTests`
- [ ] 3.2 Build, all tests and `openspec validate --all --strict`. Verify: green locally and on the pull request
- [ ] 3.3 New `manager-clients.png` and the other changed Manager screenshots from the CI artifact `manager-screenshots`. Verify: look at the pictures; placeholders only
- [ ] 3.4 Try Copilot CLI and OpenCode 2.x on a real machine (owner)
