<#
.SYNOPSIS
  Publishes PolarionMcp.Manager.exe and polarion-mcp.exe self-contained into one folder (portable build).

.DESCRIPTION
  Until the installer exists (Change 5), CI uploads this folder as the artifact
  PolarionMcp-portable-<commit>. Unpacked anywhere in the user profile, the Manager starts from it and
  registers the polarion-mcp.exe next to it with the MCP clients. Writes nothing outside -Output.

.EXAMPLE
  ./build/Publish-Portable.ps1 -Output artifacts/PolarionMcp
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Output,
    [string] $Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (Test-Path $Output) {
    Remove-Item -Recurse -Force $Output
}

foreach ($project in 'src/PolarionMcp.Server/PolarionMcp.Server.csproj', 'src/PolarionMcp.Manager/PolarionMcp.Manager.csproj') {
    dotnet publish (Join-Path $root $project) -c Release -r $Runtime --self-contained -o $Output -p:DebugType=None
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for $project"
    }
}

foreach ($exe in 'PolarionMcp.Manager.exe', 'polarion-mcp.exe') {
    if (-not (Test-Path (Join-Path $Output $exe))) {
        throw "$exe missing in $Output"
    }
}

@'
Polarion MCP – portable build to try

1. Unpack this folder anywhere in your user profile, e.g. %LOCALAPPDATA%\PolarionMcpPortable.
2. Start PolarionMcp.Manager.exe. No admin rights are needed.
3. Add the Polarion connection in "Connections & tokens", check the projects in "Projects & fields"
   and register polarion-mcp.exe (next to the Manager) with your MCP clients in "MCP clients".

Your settings and tokens live in %LOCALAPPDATA%\PolarionMcpData, not in this folder.
'@ | Set-Content -Encoding utf8 (Join-Path $Output 'README.txt')

Write-Output "Portable build in $Output"
