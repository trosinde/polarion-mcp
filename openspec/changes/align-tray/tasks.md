# Tasks

## 1. Tray

- [x] 1.1 `Tray/TrayIcon.cs` with `TrayState` and the icon drawn in code; remove `H.NotifyIcon.Wpf` (D1, D5). Verify: CI build (Windows and Linux)
- [x] 1.2 `TrayViewModel`: status, levels, clickable connections, "Open approvals (N)", stop/resume, tooltip, token reminders (D2, D3). Verify: `ManagerViewModelTests.Tray_*`
- [x] 1.3 `Tray/TrayMenuWindow` and the wiring in `App.xaml.cs`; `MainViewModel.ShowConnection`. Verify: `ManagerViewModelTests.Tray_connection_opens_the_connection`, CI build
- [x] 1.4 Footer with version and update state (D4). Verify: CI build, owner check

## 2. Docs and check

- [x] 2.1 `openspec validate --all --strict`
- [ ] 2.2 Owner check on Windows: icon states, menu in light and dark, click and double-click, reminder balloon
