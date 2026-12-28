[CmdletBinding()]
param(
    [string]$RuntimeImage = 'mcr.microsoft.com/dotnet/core/aspnet:2.1',
    [int]$Port = 5072,
    [int]$TimeoutSeconds = 45
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$sampleDll = Join-Path $repoRoot 'samples\Legacy.OpenTelemetry.TestHost\bin\Release\netcoreapp2.1\Legacy.OpenTelemetry.TestHost.dll'
$sampleOutput = Split-Path -Parent $sampleDll
$artifactDirectory = Join-Path $repoRoot 'artifacts\integration'
$collectorConfig = Join-Path $PSScriptRoot 'collector-config.yaml'
$collectorImage = 'otel/opentelemetry-collector-contrib@sha256:a2a52e43c1a80aa94120ad78c2db68780eb90e6d11c8db5b3ce2f6a0cc6b5029'
$containerName = "legacy-otel-collector-$PID"
$appContainerName = "legacy-otel-app-$PID"

if (-not (Test-Path -LiteralPath $sampleDll)) {
    throw "The sample was not built at '$sampleDll'."
}

New-Item -ItemType Directory -Path $artifactDirectory -Force | Out-Null
$collectorOutput = Join-Path $artifactDirectory 'collector-export.json'
$collectorLog = Join-Path $artifactDirectory 'collector.log'
$appLog = Join-Path $artifactDirectory 'collector-sample.container.log'
$appStarted = $false

if (Test-Path -LiteralPath $collectorOutput) {
    Remove-Item -LiteralPath $collectorOutput -Force
}

if (Test-Path -LiteralPath $collectorOutput) {
    throw "Unable to remove stale collector output at '$collectorOutput'."
}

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

    $appArguments = @(
        'run',
        '--detach',
        '--name', $appContainerName,
        '--network', 'host',
        '--volume', "${sampleOutput}:/app:ro",
        '--env', 'ASPNETCORE_ENVIRONMENT=Development',
        '--env', 'Observability__ExportEnabled=true',
        '--env', 'Observability__Otlp__Endpoint=http://127.0.0.1:4318',
        '--env', 'Observability__Otlp__AllowInsecureHttp=true',
        $RuntimeImage,
        'dotnet',
        '/app/Legacy.OpenTelemetry.TestHost.dll',
        '--urls', "http://127.0.0.1:$Port"
    )
    & docker @appArguments | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "The legacy application container could not be started with image '$RuntimeImage'."
    }
    $appStarted = $true

    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $response = $null
    while ([DateTime]::UtcNow -lt $deadline) {
        $running = (& docker inspect --format '{{.State.Running}}' $appContainerName 2>$null)
        if ($running -notcontains 'true') {
            $exitCode = (& docker inspect --format '{{.State.ExitCode}}' $appContainerName 2>$null)
            throw "The collector sample container exited before serving requests with code $exitCode."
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
    if ($appStarted) {
        & docker logs $appContainerName 2>&1 | Set-Content $appLog
        & docker rm -f $appContainerName 2>$null | Out-Null
    }

    & docker logs $containerName 2>&1 | Set-Content $collectorLog
    & docker rm -f $containerName 2>$null | Out-Null
}
