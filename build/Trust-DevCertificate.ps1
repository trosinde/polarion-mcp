<#
.SYNOPSIS
    CI only: creates the ASP.NET Core development certificate and trusts it machine-wide, so the
    integration tests can reach the Polarion simulator over HTTPS with the default certificate check.
.DESCRIPTION
    `dotnet dev-certs https --trust` can show a confirmation dialog on Windows. A CI runner has no one
    to click it, so the certificate goes into LocalMachine\Root instead (the runner has admin rights).
    On a developer machine use `dotnet dev-certs https --trust` once.
#>
$ErrorActionPreference = 'Stop'

dotnet dev-certs https | Out-Host
$devCertOid = '1.3.6.1.4.1.311.84.1.1'
$cert = Get-ChildItem Cert:\CurrentUser\My |
    Where-Object { $_.Extensions.Oid.Value -contains $devCertOid -and $_.NotAfter -gt (Get-Date) } |
    Sort-Object NotAfter -Descending |
    Select-Object -First 1
if (-not $cert) {
    Write-Output '::error::No ASP.NET Core development certificate found in CurrentUser\My'
    exit 1
}

$file = Join-Path ([IO.Path]::GetTempPath()) 'polarion-sim-devcert.cer'
Export-Certificate -Cert $cert -FilePath $file -Type CERT | Out-Null
Import-Certificate -FilePath $file -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
Remove-Item $file
Write-Output "Trusted development certificate $($cert.Thumbprint) (valid until $($cert.NotAfter.ToString('yyyy-MM-dd')))"
