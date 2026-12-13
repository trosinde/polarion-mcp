## 1. Foundation

- [x] 1.1 Move the connection test (add, test, set-token, report) from `ConnectionCommand` into a connection service in `PolarionMcp.Core`, `ConnectionCommand` prints its report; verify with the existing connection command tests unchanged and green.
- [x] 1.2 Add view model base, command and `IUiDispatcher` to `PolarionMcp.Manager.Core`; verify with a unit test that a property change raises `PropertyChanged` and a command honours `CanExecute`.
- [x] 1.3 Create `src/PolarionMcp.Manager` (net10.0-windows, WPF, `EnableWindowsTargeting`, package `H.NotifyIcon.Wpf` pinned in `Directory.Packages.props`) and add it to the solution; verify `dotnet build PolarionMcp.slnx -c Release` on Linux and on Windows CI without warnings.
- [x] 1.4 Single instance with the mutex and the `show` message; verify with a Windows test that starts two Manager processes and sees the second exit with code 0.

## 2. Tray and approvals

- [x] 2.1 Tray icon, tooltip and menu ("Open manager", "Show open approval (n)", "Stop all server instances", "Start with Windows", "Exit"); closing the window keeps the tray; verify with the tray view model tests on Linux and a render test on Windows.
- [x] 2.2 Approval queue model and window (summary, tool, connection, project, why asked, countdown, "Allow", "Deny", waiting count, withdraw on `ApprovalClosed`); verify with Linux tests against `ManagerHost` and a fake server channel for allow, deny, timeout and two requests, and a render test on Windows.
- [x] 2.3 "Start with Windows" through the HKCU Run key behind an interface; verify with a Linux test of the view model and a Windows test on a test value name that is removed afterwards.

## 3. Views

- [x] 3.1 Main window with navigation and light/dark theme; verify with a Windows render test in both themes.
- [x] 3.2 Overview (instances, connections, calls and errors today, approvals, clients, "Pause", "Resume"); verify with Linux view model tests on a fixture audit log and a fake host, including "Paused by the user" end to end over the pipe.
- [x] 3.3 Connections & tokens (add, test, replace token, remove, features, expiry colours, token field never filled); verify with Linux view model tests against the fake Polarion including the 401 case "nothing saved".
- [x] 3.4 Projects & fields (visibility switch, requirement types auto/manual, work item types, link roles, fields on demand); verify with Linux view model tests and that a hidden project is refused by `ToolExecutor`.
- [x] 3.5 Tools & permissions (groups and tools per level, inherited faded, reset, effective mode, System not editable, no write or history group); verify with Linux view model tests that save and reload `permissions.json` and compare with `PermissionResolver`.
- [x] 3.6 MCP clients (states, write with backup, refuse invalid JSON, copy command, WSL snippet, remove); verify with Linux service tests on temporary files and a test that no written file contains the token of a test connection.
- [x] 3.7 Log (period, client, project and result filters, summary, Export CSV, Open folder); verify with Linux view model tests on a fixture log and the exported CSV.
- [x] 3.8 First start without a separate window (the first-start wizard was removed after owner feedback: it opened on its own and duplicated "Connections & tokens"); verify with a Linux view model test.

## 4. Build, docs and checks

- [ ] 4.1 Windows CI: build the Manager, run `tests/PolarionMcp.ManagerTests`, publish server and Manager self-contained into one folder and upload `PolarionMcp-portable-<sha>.zip`; verify on the pull request that the artifact is attached and that the Manager starts from it on Windows (owner check).
- [x] 4.2 Manual: write the approvals chapter, add the Manager sections to the chapters on connections, projects, permissions, clients and the log, with PNG screenshots rendered from example data; verify with `DocumentationTests` (no "Follows with the tray Manager (Change 4)." left, every image present, no test data).
- [x] 4.3 README status and `docs/developer.md` (Manager project, how to run it, screenshots); verify by review and `DocumentationTests`.
- [ ] 4.4 Owner acceptance on Windows with the artifact: first start, add a connection, set a permission to Ask, approve a call from Claude Code, see it in the log; verify as a manual check by the owner.
- [x] 4.5 Full checks: build, unit tests, integration fast set, `openspec validate --all --strict`; verify all green on the pull request.

## 5. Fixes from the owner acceptance (4.4)

- [x] 5.1 Navigation did not switch pages: the radio buttons passed the page as an enum while the converter accepted only a string and dropped every click. Navigation is now a list bound to `MainViewModel.CurrentNav` as in the AzDO MCP Manager, and the converter accepts enum values; verify with a Windows test that selects every navigation entry through the binding and checks the page, and that the Connections page offers a new connection when none is set up.
- [x] 5.2 Main window frame as in the AzDO MCP Manager: navigation icons (Segoe Fluent Icons), content panel with its own background, border and rounded corner, page titles 28 px; verify with the render tests in both themes and the screenshots.
- [x] 5.3 All pages laid out as in the AzDO MCP Manager: Overview (status pill, four figures, connection table with footnote, clients row, links to the pages), Projects & fields (list | types and fields | write switch, footnotes), Tools & permissions (table with the Allowed / Ask / Blocked switch, ↺ reset, effective pill, footnotes), MCP clients (cards in two columns, program path card), Log (filters in the header, calls | details with undo); verify with the render tests of every page in both themes and a unit test for the mode switch.
- [ ] 5.4 Owner check on Windows: navigation works, a connection can be added from the Manager, the pages look like the AzDO MCP Manager.

## Workflow follow-up

- Pull request, squash merge with green checks, then `/opsx:archive`.
