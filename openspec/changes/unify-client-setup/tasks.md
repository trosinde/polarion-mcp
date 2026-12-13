# Tasks

## 1. Client setup

- [x] 1.1 Take over the JSONC editor from AzDO MCP with its tests. Verify: `ClientSetupFamilyTests.Opencode_jsonc_comments_are_kept`, `Claude_desktop_keeps_other_servers_and_backs_up`, `Invalid_file_is_not_written`, `Empty_file_gets_the_entry`
- [x] 1.2 `ClientLocations` from user profile and `%APPDATA%`, status detection for the five clients, backup name, VS Code workspace file, Claude Code "Run" (D2, D3). Verify: `ClientSetupFamilyTests.Claude_*`, `Vscode_user_and_workspace`, `Writing_twice_replaces_the_entry`, `No_token_or_url_in_client_files`
- [x] 1.3 `McpClientKind.CopilotCli`: config path, entry, command, write, detect, CLI lookup (D4). Verify: `ClientSetupFamilyTests.Copilot_cli_*`
- [x] 1.4 `McpClientKind.OpenCode`: format 1.x/2.x, write into the detected level, entry on both levels, status detail (D5). Verify: `ClientSetupFamilyTests.Opencode_*`
- [x] 1.5 OpenCode in WSL: path conversion, entry, prompt (D2). Verify: `ClientSetupFamilyTests.Wsl_*`
- [x] 1.6 Prompts, prompt targets and test question (D7). Verify: `ClientSetupFamilyTests.*_prompt_*`, `Prompts_contain_no_token_url_or_project_name`, `Test_question_with_and_without_a_project`

## 2. Page

- [x] 2.1 `IShell` with `ShowInfo`, `ShowError` and `PickFolder` (D8). Verify: CI build (Windows), `ClientSetupFamilyTests.Page_*` with `RecordingShell`
- [x] 2.2 `ToolCard` with CLI/Desktop toggle, `ClientsViewModel.Tools`, OpenCode Desktop side, folded prompt (D1). Verify: `ClientSetupFamilyTests.Page_*`; the existing client tests in `ManagerViewModelTests` are adapted, none is dropped without a replacement
- [x] 2.3 `ClientsView.xaml` after the artboard with the theme keys of this app. Verify: `ManagerUiTests` render the page in both themes on Windows
- [x] 2.4 Overview lists the five clients with "active", "set up" or "not set up" (D9). Verify: `ManagerViewModelTests`

## 3. Docs and checks

- [x] 3.1 Manual chapters 8 and 10, client lists in README and manual. Verify: `DocumentationTests`
- [x] 3.2 Build, all tests and `openspec validate --all --strict`. Verify: green locally and on the pull request
- [ ] 3.3 New `manager-clients.png` and the other changed Manager screenshots from the CI artifact `manager-screenshots`. Verify: look at the pictures; placeholders only
- [ ] 3.4 Try Copilot CLI and OpenCode 2.x on a real machine (owner)
