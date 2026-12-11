# 3. Installation

Polarion MCP is one program, `polarion-mcp.exe`. It runs as your normal Windows user, needs no admin
rights and writes only into your user profile. This chapter covers building it, updating it and
removing it. For a guided first setup, follow [chapter 2](02-getting-started.md) instead.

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
Set-Alias polarion-mcp "$env:LOCALAPPDATA\PolarionMcp\bin\polarion-mcp.exe"
polarion-mcp --version
```

The last command prints the program name and its version:

![PowerShell running polarion-mcp --version, which prints polarion-mcp 0.0.0-dev](images/cli-version.svg)

`Set-Alias` lasts for the current PowerShell window. The rest of this manual writes `polarion-mcp`
for the program; to have the alias in every window, add the `Set-Alias` line to your PowerShell
profile (`notepad $PROFILE`).

## Update

Close your AI clients, so that no `polarion-mcp.exe` is running, and run the same `dotnet publish`
command on the new source code. Your connections, tokens, permissions and the activity log stay as
they are: they live in a different folder.

`%LOCALAPPDATA%\PolarionMcp\` is the program folder. Your settings and tokens live apart from it in
`%LOCALAPPDATA%\PolarionMcpData\` (see [chapter 11](11-data-and-privacy.md)), so you can replace or
delete the program folder without losing them.

## Portable build with the Manager

Until the installer exists, every build of the project on GitHub carries a portable build: the
artifact `PolarionMcp-portable-<commit>` of the CI run. It holds `PolarionMcp.Manager.exe` and
`polarion-mcp.exe`, self-contained, so no .NET installation is needed.

1. Unpack the folder anywhere in your user profile, for example `%LOCALAPPDATA%\PolarionMcpPortable`.
2. Start `PolarionMcp.Manager.exe`. No admin rights, no UAC prompt.
3. The first start guides you through the connection and the MCP clients
   ([chapter 2](02-getting-started.md)).

![The first-start window of Polarion MCP Manager at the step Connection](images/manager-first-start.png)

The Manager registers the `polarion-mcp.exe` next to it with your clients. "Start with Windows" in
the tray menu starts the Manager at sign-in.

## Installer

Follows in a later change: a per-user installer without admin rights.

## Uninstall

Delete `%LOCALAPPDATA%\PolarionMcp\` and remove the server from your MCP clients
([chapter 8](08-mcp-clients.md)). To remove your connections, tokens and the activity log as well,
delete `%LOCALAPPDATA%\PolarionMcpData\`.
