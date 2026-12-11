<#
.SYNOPSIS
    Fails when an integration test was skipped. The stdio tests skip without DPAPI or without a trusted
    development certificate; in CI that is a broken setup and must not pass as green.
.PARAMETER Folder
    Folder with the TRX files. Only the results of PolarionMcp.IntegrationTests are checked: files named
    *IntegrationTests*.trx, or files whose tests come from that assembly (dotnet test --solution names
    the TRX files itself).
#>
param([Parameter(Mandatory)][string] $Folder)
$ErrorActionPreference = 'Stop'

$files = @()
foreach ($f in Get-ChildItem $Folder -Filter '*.trx' -Recurse -ErrorAction SilentlyContinue) {
    [xml]$trx = Get-Content $f.FullName -Raw
    $storages = @($trx.TestRun.TestDefinitions.UnitTest | ForEach-Object { "$($_.storage)" })
    if ($f.Name -like '*IntegrationTests*' -or ($storages -match 'PolarionMcp\.IntegrationTests')) {
        $files += [pscustomobject]@{ File = $f; Trx = $trx }
    }
}
if ($files.Count -eq 0) {
    Write-Output "::error::No integration test results in $Folder"
    exit 1
}

$skipped = 0
foreach ($entry in $files) {
    $trx = $entry.Trx
    foreach ($r in $trx.TestRun.Results.UnitTestResult | Where-Object outcome -eq 'NotExecuted') {
        $skipped++
        $reason = "$($r.Output.StdOut) $($r.Output.ErrorInfo.Message)".Trim() -replace '\r?\n', ' '
        $title = "$($r.testName)" -replace '%', '%25' -replace ',', '%2C' -replace ':', '%3A'
        Write-Output "::error title=Skipped $title::$reason"
    }
}

if ($skipped -gt 0) {
    Write-Output "::error::$skipped integration test(s) skipped"
    exit 1
}

Write-Output "No integration test skipped ($(@($files | ForEach-Object { $_.File.Name }) -join ', '))."
