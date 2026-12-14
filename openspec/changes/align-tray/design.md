# Design

## D1 Reference

`trosinde/SonarQube-mcp`, `src/SonarMcp.Manager/Tray/` and `trosinde/AzDO-mcp` after `align-tray`: `TrayIcon`
(WinForms `NotifyIcon`, icon drawn in code, `TrayState`), `TrayMenuWindow` (borderless WPF window, 36 px lines, closes
on deactivation and Esc). Polarion keeps its glyph and its blue tile `#005FB8`.

## D2 State mapping

`IsStopped` → Stopped; `OverallLevel` Error → Error; Warning or an open approval → Attention; else Running. A connection
is Error when it is not usable or its token is expired, Warning when its token expires within the reminder days.

## D3 Stop and resume

The tray uses `ManagerHost.PauseAsync` / `ResumeAsync` like the Overview. Asking servers to exit
(`RequestServersExitAsync`) stays for the update only.

## D4 Footer

`MainViewModel.FooterVersion` and `FooterVersionCommand`; the app fills the text ("Check for updates", "up to date",
"Update to x available", "Portable", "Updates: error") and handles the click.

## D5 Dependency

No new package; `H.NotifyIcon.Wpf` is removed. The Manager sets `UseWindowsForms` and removes the WinForms global usings
as AzDO MCP does.
