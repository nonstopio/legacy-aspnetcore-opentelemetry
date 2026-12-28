[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$artifactDirectory = Join-Path $repoRoot 'artifacts\dependency-audit'
$nugetConfig = Join-Path $repoRoot 'NuGet.config'
$baselinePath = Join-Path $repoRoot 'security\accepted-vulnerabilities.json'
$projects = @(
    (Join-Path $repoRoot 'src\Legacy.OpenTelemetry\Legacy.OpenTelemetry.csproj'),
    (Join-Path $repoRoot 'samples\Legacy.OpenTelemetry.TestHost\Legacy.OpenTelemetry.TestHost.csproj')
)

New-Item -ItemType Directory -Path $artifactDirectory -Force | Out-Null
$baseline = (Get-Content -LiteralPath $baselinePath -Raw | ConvertFrom-Json).advisories
$found = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)

foreach ($project in $projects) {
    $name = [System.IO.Path]::GetFileNameWithoutExtension($project)
    $outputPath = Join-Path $artifactDirectory "$name.json"
    $errorPath = Join-Path $artifactDirectory "$name.errors.log"

    & dotnet list $project package `
        --include-transitive `
        --vulnerable `
        --format json `
        --output-version 1 `
        --configfile $nugetConfig `
        1> $outputPath 2> $errorPath

    if ($LASTEXITCODE -ne 0) {
        throw "Dependency audit failed for '$project'. See '$errorPath'."
    }

    $raw = Get-Content -LiteralPath $outputPath -Raw
    foreach ($match in [regex]::Matches($raw, 'https://github\.com/advisories/(GHSA-[a-z0-9-]+)', 'IgnoreCase')) {
        [void]$found.Add($match.Groups[1].Value.ToUpperInvariant())
    }
}

$unknown = @($found | Where-Object { $_ -notin $baseline })
$summary = [ordered]@{
    generatedUtc = [DateTime]::UtcNow.ToString('O')
    projects = $projects
    advisories = @($found | Sort-Object)
    unknownAdvisories = @($unknown | Sort-Object)
}
$summary | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $artifactDirectory 'summary.json') -Encoding utf8

if ($unknown.Count -gt 0) {
    throw "Dependency audit found unreviewed advisories: $($unknown -join ', ')"
}

Write-Host "Dependency audit passed. Reviewed advisories: $($found.Count)."
