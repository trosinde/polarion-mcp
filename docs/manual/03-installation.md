# 2. Installation

## Requirements

- Windows 10 or 11, no admin rights.
- A Polarion server with the REST API enabled.
- A personal access token for that server. Create it in Polarion under your user account
  ("Personal Access Token") with an expiry date you note down.

## Install from source

Until the installer is available, build the server from a source checkout. You need the .NET 10 SDK;
the per-user install from Microsoft is enough.

```powershell
dotnet publish src/PolarionMcp.Server -c Release -o "$env:LOCALAPPDATA\PolarionMcp\bin"
& "$env:LOCALAPPDATA\PolarionMcp\bin\polarion-mcp.exe" --version
```

`%LOCALAPPDATA%\PolarionMcp\` is the program folder. Your settings and tokens live apart from it in
`%LOCALAPPDATA%\PolarionMcpData\` (see [chapter 10](10-data-and-privacy.md)), so you can replace or
delete the program folder without losing them.

## Installer

Follows in a later change: a per-user installer without admin rights, with the tray Manager.

## Uninstall

Delete `%LOCALAPPDATA%\PolarionMcp\` and remove the server from your MCP clients
([chapter 7](07-mcp-clients.md)). To remove your connections, tokens and the activity log as well,
delete `%LOCALAPPDATA%\PolarionMcpData\`.
