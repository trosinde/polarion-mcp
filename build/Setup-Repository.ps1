#Requires -Version 7.0
<#
.SYNOPSIS
  Brings the GitHub repository to the desired state of OpenSpec change setup-repository and proves it.
.DESCRIPTION
  Applies repository settings, security features, Actions settings and the ruleset "main protection",
  creates the code signing certificate and the signing secrets (Windows only), then runs the audit
  (Test-RepositorySetup.ps1). Idempotent: safe to run again.
  Exit codes: 0 everything matches, 1 deviations, 2 signing skipped on a non-Windows system.
.PARAMETER SkipSigning
  Apply and audit the GitHub settings only.
.PARAMETER SigningOnly
  Create or reuse the certificate and set the secrets only (Windows).
.PARAMETER RenewCertificate
  Create a new certificate and overwrite the secrets even if both already exist.
.EXAMPLE
  pwsh ./build/Setup-Repository.ps1 -WhatIf
  pwsh ./build/Setup-Repository.ps1 -SkipSigning
  pwsh ./build/Setup-Repository.ps1 -SigningOnly
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string] $Repository = 'trosinde/polarion-mcp',
    [switch] $SkipSigning,
    [switch] $SigningOnly,
    [switch] $RenewCertificate
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'RepositoryState.ps1')
. (Join-Path $PSScriptRoot 'Test-RepositorySetup.ps1') -Repository $Repository

$CertSubject = 'CN=Polarion MCP Manager'
$CerPath = Join-Path $PSScriptRoot 'signing/PolarionMcp.cer'
$SecretNames = 'SIGNING_PFX_BASE64', 'SIGNING_PFX_PASSWORD'

if ($SkipSigning -and $SigningOnly) { throw 'Use either -SkipSigning or -SigningOnly, not both.' }

function Set-GhState {
    param([string] $What, [string] $Path, [string] $Method, [object] $Body)
    if ($PSCmdlet.ShouldProcess("$Repository", $What)) {
        Invoke-GhApi -Path $Path -Method $Method -Body $Body | Out-Null
        Write-Host "Applied: $What"
    }
}

function Set-GitHubSettings {
    $body = [ordered]@{}
    foreach ($k in $script:DesiredRepo.Keys) { if ($k -ne 'visibility') { $body[$k] = $script:DesiredRepo[$k] } }
    $body.visibility = $script:DesiredRepo.visibility
    Set-GhState 'repository settings' "repos/$Repository" PATCH $body

    # Dependabot security updates need vulnerability alerts first.
    Set-GhState 'vulnerability alerts' "repos/$Repository/vulnerability-alerts" PUT $null
    $sec = [ordered]@{}
    foreach ($k in $script:DesiredSecurity.Keys) { $sec[$k] = @{ status = $script:DesiredSecurity[$k] } }
    Set-GhState 'security features' "repos/$Repository" PATCH ([ordered]@{ security_and_analysis = $sec })
    Set-GhState 'private vulnerability reporting' "repos/$Repository/private-vulnerability-reporting" PUT $null

    Set-GhState 'Actions permissions' "repos/$Repository/actions/permissions" PUT $script:DesiredActions
    Set-GhState 'Actions workflow token' "repos/$Repository/actions/permissions/workflow" PUT $script:DesiredWorkflow
    try {
        Set-GhState 'fork pull request approval' "repos/$Repository/actions/permissions/fork-pr-contributor-approval" PUT @{ approval_policy = $script:DesiredForkApproval }
    } catch {
        Write-Warning "Could not set fork pull request approval ($($_.Exception.Message)). Set it manually: Settings > Actions > General > 'Approval for running fork pull request workflows from contributors' > 'Require approval for first-time contributors'."
    }

    $existing = @(Invoke-GhApi "repos/$Repository/rulesets?includes_parents=false" | Where-Object { $_.name -eq $script:RulesetName })
    if ($existing.Count -gt 1) {
        throw "Found $($existing.Count) rulesets named '$($script:RulesetName)'. Remove the extra ones manually, then run again."
    }
    if ($existing.Count -eq 1) {
        Set-GhState "update ruleset '$($script:RulesetName)'" "repos/$Repository/rulesets/$($existing[0].id)" PUT $script:DesiredRuleset
    } else {
        Set-GhState "create ruleset '$($script:RulesetName)'" "repos/$Repository/rulesets" POST $script:DesiredRuleset
    }
}

function Set-SigningCertificate {
    $secrets = @(& gh secret list -R $Repository --json name --jq '.[].name' 2>$null)
    $haveSecrets = @($SecretNames | Where-Object { $_ -in $secrets }).Count -eq $SecretNames.Count
    $cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
        Where-Object { $_.Subject -eq $CertSubject -and $_.NotAfter -gt (Get-Date) } |
        Sort-Object NotAfter -Descending | Select-Object -First 1

    if ($cert -and $haveSecrets -and -not $RenewCertificate) {
        Write-Host "Signing certificate: reused $($cert.Thumbprint) (valid until $($cert.NotAfter.ToString('yyyy-MM-dd'))); secrets unchanged."
        if (-not (Test-Path $CerPath)) { Export-PublicCertificate $cert }
        return
    }
    if (-not $PSCmdlet.ShouldProcess($Repository, "create certificate '$CertSubject' and set $($SecretNames -join ', ')")) { return }

    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $CertSubject `
        -CertStoreLocation Cert:\CurrentUser\My -KeyAlgorithm RSA -KeyLength 3072 `
        -HashAlgorithm SHA256 -KeyExportPolicy Exportable -NotAfter (Get-Date).AddYears(3)

    $pfxPath = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName() + '.pfx')
    $password = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    try {
        $secure = ConvertTo-SecureString $password -AsPlainText -Force
        Export-PfxCertificate -Cert $cert -FilePath $pfxPath -Password $secure | Out-Null
        $pfxBase64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes($pfxPath))
        # Secrets only via stdin, never as command-line arguments or output.
        $pfxBase64 | & gh secret set SIGNING_PFX_BASE64 -R $Repository | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'gh secret set SIGNING_PFX_BASE64 failed.' }
        $password | & gh secret set SIGNING_PFX_PASSWORD -R $Repository | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'gh secret set SIGNING_PFX_PASSWORD failed.' }
    } finally {
        if (Test-Path $pfxPath) { Remove-Item $pfxPath -Force }
        $password = $null; $pfxBase64 = $null
    }
    Export-PublicCertificate $cert
    Write-Host "Signing certificate: created $($cert.Thumbprint) (valid until $($cert.NotAfter.ToString('yyyy-MM-dd'))); secrets set."
    Write-Host "Next: commit build/signing/PolarionMcp.cer and add the thumbprint to SECURITY.md."
}

function Export-PublicCertificate($cert) {
    New-Item -ItemType Directory -Force -Path (Split-Path $CerPath) | Out-Null
    Export-Certificate -Cert $cert -FilePath $CerPath -Type CERT | Out-Null
    Write-Host "Public certificate written to $CerPath"
}

Assert-Gh
Write-Host "Setup of $Repository"
$signingSkipped = $false

if (-not $SigningOnly) { Set-GitHubSettings }

if (-not $SkipSigning) {
    if ($IsWindows) { Set-SigningCertificate }
    else {
        Write-Host 'Signing certificate: skipped (Windows only) – run on Windows or pass -SkipSigning'
        $signingSkipped = $true
    }
}

Write-Host ''
$diff = Write-RepositoryAudit (Get-RepositoryAudit $Repository)
if (-not $SkipSigning -and $IsWindows -and -not $WhatIfPreference) {
    $secrets = @(& gh secret list -R $Repository --json name --jq '.[].name' 2>$null)
    foreach ($s in $SecretNames) { Write-Host ($(if ($s -in $secrets) { "OK   secret.$s" } else { $diff++; "DIFF secret.$s expected=set actual=<missing>" })) }
}
if ($diff -gt 0) { exit 1 }
if ($signingSkipped) { exit 2 }
exit 0
