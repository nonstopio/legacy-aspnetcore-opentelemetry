[CmdletBinding()]
param(
    [string]$RuntimeRoot = $env:DOTNET_ROOT,
    [int]$Port = 5071,
    [int]$TimeoutSeconds = 30
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$sampleDll = Join-Path $repoRoot 'samples\Legacy.OpenTelemetry.TestHost\bin\Release\netcoreapp2.1\Legacy.OpenTelemetry.TestHost.dll'
$artifactDirectory = Join-Path $repoRoot 'artifacts\integration'

if ([String]::IsNullOrWhiteSpace($RuntimeRoot)) {
    $RuntimeRoot = Split-Path -Parent (Get-Command dotnet).Source
}

$dotnetExe = Join-Path $RuntimeRoot 'dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnetExe)) {
    $dotnetExe = Join-Path $RuntimeRoot 'dotnet'
}

if (-not (Test-Path -LiteralPath $dotnetExe)) {
    throw "The legacy dotnet host was not found under '$RuntimeRoot'."
}

if (-not (Test-Path -LiteralPath $sampleDll)) {
    throw "The sample was not built at '$sampleDll'."
}

$runtimeList = & $dotnetExe --list-runtimes
if (-not ($runtimeList -match 'Microsoft\.NETCore\.App 2\.1\.30') -or
    -not ($runtimeList -match 'Microsoft\.AspNetCore\.App 2\.1\.30')) {
    throw 'The required .NET Core 2.1.30 and ASP.NET Core 2.1.30 runtimes are not installed.'
}

New-Item -ItemType Directory -Path $artifactDirectory -Force | Out-Null
$process = New-Object System.Diagnostics.Process
$started = $false
$process.StartInfo.FileName = $dotnetExe
$process.StartInfo.Arguments = '"{0}" --urls http://127.0.0.1:{1}' -f $sampleDll, $Port
$process.StartInfo.WorkingDirectory = $repoRoot
$process.StartInfo.UseShellExecute = $false
$process.StartInfo.RedirectStandardOutput = $true
$process.StartInfo.RedirectStandardError = $true
$env:ASPNETCORE_ENVIRONMENT = 'Production'
$env:Observability__ExportEnabled = 'false'
$env:DOTNET_ROOT = $RuntimeRoot

try {
    [void]$process.Start()
    $started = $true
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $response = $null

    while ([DateTime]::UtcNow -lt $deadline) {
        if ($process.HasExited) {
            throw "The legacy sample exited before serving requests with code $($process.ExitCode)."
        }

        try {
            $response = Invoke-WebRequest -Uri "http://127.0.0.1:$Port/test" -UseBasicParsing -TimeoutSec 2
            if ($response.StatusCode -eq 200 -and $response.Content -match '"status":"ok"') {
                break
            }
        }
        catch {
            Start-Sleep -Milliseconds 250
        }
    }

    if ($null -eq $response -or $response.StatusCode -ne 200 -or $response.Content -notmatch '"status":"ok"') {
        throw "The legacy sample did not return the expected response within $TimeoutSeconds seconds."
    }

    Write-Host 'Legacy .NET Core 2.1 runtime smoke test passed.'
}
finally {
    if ($started -and -not $process.HasExited) {
        $process.Kill()
        [void]$process.WaitForExit(5000)
    }

    if ($null -ne $process) {
        $process.StandardOutput.ReadToEnd() | Set-Content (Join-Path $artifactDirectory 'legacy-runtime.stdout.log')
        $process.StandardError.ReadToEnd() | Set-Content (Join-Path $artifactDirectory 'legacy-runtime.stderr.log')
        $process.Dispose()
    }
}
