<#
  Coverage gate (spec build-frame, requirement Coverage gate: PolarionMcp.Core at least 80 % line coverage).
  Merges all Cobertura files below -Results: a line counts as covered if any test run hit it.
  Used by CI; also runs locally: pwsh build/coverage-gate.ps1 -Results TestResults
#>
param(
    [string] $Results = "TestResults",
    [string] $Package = "PolarionMcp.Core",
    [double] $Minimum = 80
)

$files = Get-ChildItem -Path $Results -Recurse -Filter *.cobertura.xml
if (-not $files) { Write-Error "No Cobertura files below $Results"; exit 1 }

$lines = @{}
foreach ($file in $files) {
    [xml] $xml = Get-Content -Raw $file.FullName
    foreach ($pkg in $xml.coverage.packages.package | Where-Object { $_.name -eq $Package }) {
        foreach ($class in $pkg.classes.class) {
            foreach ($line in $class.lines.line) {
                $key = "$($class.filename):$($line.number)"
                $hit = [int64] $line.hits -gt 0
                if (-not $lines.ContainsKey($key)) { $lines[$key] = $hit } elseif ($hit) { $lines[$key] = $true }
            }
        }
    }
}

if ($lines.Count -eq 0) { Write-Error "Package $Package not found in coverage results"; exit 1 }
$covered = @($lines.Values | Where-Object { $_ }).Count
$rate = [math]::Round(100.0 * $covered / $lines.Count, 1)
Write-Host "$Package line coverage: $rate % ($covered of $($lines.Count) lines), minimum $Minimum %"
if ($rate -lt $Minimum) { Write-Error "Coverage below $Minimum %"; exit 1 }
