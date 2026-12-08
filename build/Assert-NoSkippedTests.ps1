<#
.SYNOPSIS
    Fails when an integration test was skipped. The stdio tests skip without DPAPI or without a trusted
    development certificate; in CI that is a broken setup and must not pass as green.
.PARAMETER Folder
    Folder with the TRX files; only files named *IntegrationTests*.trx are checked.
#>
param([Parameter(Mandatory)][string] $Folder)
$ErrorActionPreference = 'Stop'

$files = @(Get-ChildItem $Folder -Filter '*IntegrationTests*.trx' -Recurse -ErrorAction SilentlyContinue)
if ($files.Count -eq 0) {
    Write-Output "::error::No integration test results in $Folder"
    exit 1
}

$skipped = 0
foreach ($f in $files) {
    [xml]$trx = Get-Content $f.FullName -Raw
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

Write-Output 'No integration test skipped.'
