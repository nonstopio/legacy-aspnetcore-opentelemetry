[CmdletBinding()]
param(
    [string]$RuntimeRoot = $env:DOTNET_ROOT,
    [int]$Port = 5072,
    [int]$TimeoutSeconds = 45
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$sampleDll = Join-Path $repoRoot 'samples\Legacy.OpenTelemetry.TestHost\bin\Release\netcoreapp2.1\Legacy.OpenTelemetry.TestHost.dll'
$artifactDirectory = Join-Path $repoRoot 'artifacts\integration'
$collectorConfig = Join-Path $PSScriptRoot 'collector-config.yaml'
$collectorImage = 'otel/opentelemetry-collector-contrib@sha256:a2a52e43c1a80aa94120ad78c2db68780eb90e6d11c8db5b3ce2f6a0cc6b5029'
$containerName = "legacy-otel-collector-$PID"

if ([String]::IsNullOrWhiteSpace($RuntimeRoot)) {
    $RuntimeRoot = Split-Path -Parent (Get-Command dotnet).Source
}

$dotnetExe = Join-Path $RuntimeRoot 'dotnet'
if ($IsWindows) {
    $dotnetExe = Join-Path $RuntimeRoot 'dotnet.exe'
}

if (-not (Test-Path -LiteralPath $dotnetExe)) {
    throw "The legacy dotnet host was not found under '$RuntimeRoot'."
}

New-Item -ItemType Directory -Path $artifactDirectory -Force | Out-Null
$collectorOutput = Join-Path $artifactDirectory 'collector-export.json'
$collectorLog = Join-Path $artifactDirectory 'collector.log'
$process = $null
$started = $false

try {
    & docker rm -f $containerName 2>$null | Out-Null
    & docker run --detach --name $containerName --network host `
        --volume "${collectorConfig}:/etc/otelcol-contrib/config.yaml:ro" `
        --volume "${artifactDirectory}:/var/lib/otelcol" `
        $collectorImage --config=/etc/otelcol-contrib/config.yaml | Out-Null

    Start-Sleep -Seconds 3
    $health = Invoke-WebRequest -Uri 'http://127.0.0.1:13133/' -UseBasicParsing -TimeoutSec 5
    if ($health.StatusCode -ne 200) {
        throw 'The OpenTelemetry Collector health endpoint did not return HTTP 200.'
    }

    $process = New-Object System.Diagnostics.Process
    $process.StartInfo.FileName = $dotnetExe
    $process.StartInfo.Arguments = '"{0}" --urls http://127.0.0.1:{1}' -f $sampleDll, $Port
    $process.StartInfo.WorkingDirectory = $repoRoot
    $process.StartInfo.UseShellExecute = $false
    $process.StartInfo.RedirectStandardOutput = $true
    $process.StartInfo.RedirectStandardError = $true
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:Observability__ExportEnabled = 'true'
    $env:Observability__Otlp__Endpoint = 'http://127.0.0.1:4318'
    $env:Observability__Otlp__AllowInsecureHttp = 'true'
    $env:DOTNET_ROOT = $RuntimeRoot
    [void]$process.Start()
    $started = $true

    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $response = $null
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($process.HasExited) {
            throw "The collector sample exited before serving requests with code $($process.ExitCode)."
        }

        try {
            $response = Invoke-WebRequest -Uri "http://127.0.0.1:$Port/test" -UseBasicParsing -TimeoutSec 2
            if ($response.StatusCode -eq 200) {
                break
            }
        }
        catch {
            Start-Sleep -Milliseconds 250
        }
    }

    if ($null -eq $response -or $response.StatusCode -ne 200) {
        throw "The collector sample did not return HTTP 200 within $TimeoutSeconds seconds."
    }

    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        if (Test-Path -LiteralPath $collectorOutput) {
            $exported = Get-Content -LiteralPath $collectorOutput -Raw
            if ($exported -match 'resourceSpans' -and
                $exported -match 'resourceLogs' -and
                $exported -match 'Legacy\.OpenTelemetry\.TestHost') {
                Write-Host 'OTLP collector interoperability smoke test passed.'
                return
            }
        }

        Start-Sleep -Seconds 1
    }

    throw 'The collector did not receive both trace and log records from the sample.'
}
finally {
    if ($started -and -not $process.HasExited) {
        $process.Kill()
        [void]$process.WaitForExit(5000)
    }

    if ($null -ne $process) {
        $process.StandardOutput.ReadToEnd() | Set-Content (Join-Path $artifactDirectory 'collector-sample.stdout.log')
        $process.StandardError.ReadToEnd() | Set-Content (Join-Path $artifactDirectory 'collector-sample.stderr.log')
        $process.Dispose()
    }

    & docker logs $containerName 2>&1 | Set-Content $collectorLog
    & docker rm -f $containerName 2>$null | Out-Null
}
