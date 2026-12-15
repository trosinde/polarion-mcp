# 3. Installation

Polarion MCP consists of two programs: the tray app `PolarionMcp.Manager.exe` and the server
`polarion-mcp.exe`, which your AI clients start. Both run as your normal Windows user, need no admin
rights and write only into your user profile. This chapter covers installing, updating and removing
them. For a guided first setup, follow [chapter 2](02-getting-started.md) instead.

## Requirements

- Windows 10 or 11, no admin rights. No .NET installation: the programs bring their own runtime.
- A Polarion server with the REST API enabled.
- A personal access token for that server. Create it in Polarion under your user account
  ("Personal Access Token") with an expiry date you note down.

## Download

Every release on GitHub (`https://github.com/trosinde/polarion-mcp/releases`) carries:

| File | What |
| --- | --- |
| `PolarionMcp-win-Setup.exe` | Installer for your user, with updates |
| `PolarionMcp-<version>-portable.zip` | The same programs as a folder, without installation and without updates |
| `PolarionMcp-Manual-<version>.pdf` | This manual |
| `SHA256SUMS.txt` | Checksums of all files |

The programs are signed with the certificate `CN=Polarion MCP Manager`; its thumbprint is in
`SECURITY.md`. Your IT can allow the programs by this certificate instead of by folder.

## Install

1. Run `PolarionMcp-win-Setup.exe`. No admin rights, no UAC prompt.
2. The setup installs into `%LOCALAPPDATA%\PolarionMcp\`, creates the Start menu entry
   "Polarion MCP Manager", turns on "Start with Windows" and starts the Manager.
3. Set up the connection in "Connections & tokens" and the projects in "Projects & fields"
   ([chapter 2](02-getting-started.md)).

The server is always at `%LOCALAPPDATA%\PolarionMcp\current\polarion-mcp.exe`, also after updates,
so the MCP client settings never need changing. The Manager registers exactly this path.

**If Windows warns:** SmartScreen may show "Windows protected your PC" for a program it does not know
yet. Choose "More info", check that the publisher is "Polarion MCP Manager", then "Run anyway".

## Command line

The command line commands in this manual use the installed server. Give it a short name for the
current PowerShell window:

```powershell
Set-Alias polarion-mcp "$env:LOCALAPPDATA\PolarionMcp\current\polarion-mcp.exe"
polarion-mcp --version
```

The last command prints the program name and its version:

![PowerShell running polarion-mcp --version, which prints the program name and version](images/cli-version.svg)

To have the alias in every window, add the `Set-Alias` line to your PowerShell profile
(`notepad $PROFILE`).

## Update

The installed Manager looks for a new release at every start and every six hours while it runs. A
prerelease installation (for example 0.3.0-rc.1) also gets newer prereleases; a regular one only regular
releases. Nothing is installed without your confirmation. The footer of the main window shows the
version and the update state, for example "v0.3.0 · Update to 0.4.0 available"; a click on it offers the
update, or checks for one when none is known. After you confirm, the
Manager asks running server instances to exit, installs the update and restarts in the tray. Your AI
clients start the new server on their next call.

Your connections, tokens, permissions and the activity log stay as they are: they live apart from the
program in `%LOCALAPPDATA%\PolarionMcpData\` (see [chapter 11](11-data-and-privacy.md)).

## Portable

For machines where the installer is not allowed, unpack `PolarionMcp-<version>-portable.zip` anywhere
in your user profile, for example `%LOCALAPPDATA%\PolarionMcpPortable`, and start
`PolarionMcp.Manager.exe`. The Manager registers the `polarion-mcp.exe` next to it with your clients.
The portable folder does not update itself: to update, replace the folder with the one from a newer
zip while no server is running.

## Uninstall

Remove "Polarion MCP Manager" under Settings → Apps. This deletes `%LOCALAPPDATA%\PolarionMcp\` and
the "Start with Windows" entry. Remove the server from your MCP clients as well
([chapter 8](08-mcp-clients.md)). For the portable folder, delete the folder.

Your connections, tokens and the activity log stay, so a new installation finds them again. To remove
them as well, delete `%LOCALAPPDATA%\PolarionMcpData\`.
