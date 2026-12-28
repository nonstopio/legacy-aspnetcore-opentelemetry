[CmdletBinding()]
param(
    [string]$PackageDirectory,
    [string]$RuntimeRoot = $env:DOTNET_ROOT,
    [switch]$IgnoreFailedSources
)

$ErrorActionPreference = 'Stop'
if ([String]::IsNullOrWhiteSpace($PackageDirectory)) {
    $PackageDirectory = Join-Path (Join-Path $PSScriptRoot '..\..') 'artifacts\packages\Release'
}

$package = Get-ChildItem -LiteralPath $PackageDirectory -Filter 'Legacy.OpenTelemetry.*.nupkg' -File |
    Where-Object { $_.Name -notlike '*.symbols.nupkg' } |
    Select-Object -First 1

if ($null -eq $package) {
    throw "No Legacy.OpenTelemetry package was found in '$PackageDirectory'."
}

$versionPrefix = 'Legacy.OpenTelemetry.'
$version = $package.BaseName.Substring($versionPrefix.Length)
$consumerRoot = Join-Path ([System.IO.Path]::GetTempPath()) "legacy-otel-package-smoke-$PID"
$consumerProject = Join-Path $consumerRoot 'Consumer.csproj'
$nugetConfig = Join-Path $consumerRoot 'NuGet.config'
$program = Join-Path $consumerRoot 'Program.cs'

New-Item -ItemType Directory -Path $consumerRoot -Force | Out-Null

try {
    $nugetConfigContent = @'
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="__PACKAGE_DIRECTORY__" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" protocolVersion="3" />
  </packageSources>
</configuration>
'@
    $nugetConfigContent.Replace('__PACKAGE_DIRECTORY__', $PackageDirectory) |
        Set-Content -LiteralPath $nugetConfig -Encoding utf8

    $consumerProjectContent = @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>netcoreapp2.1</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Legacy.OpenTelemetry" Version="__VERSION__" />
  </ItemGroup>
</Project>
'@
    $consumerProjectContent.Replace('__VERSION__', $version) |
        Set-Content -LiteralPath $consumerProject -Encoding utf8

    @'
using System;
using Legacy.OpenTelemetry;

public static class Program
{
    public static void Main()
    {
        var settings = new ObservabilitySettings
        {
            ServiceName = "package-smoke"
        };

        if (!String.Equals(settings.ServiceName, "package-smoke", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "The generated consumer could not use Legacy.OpenTelemetry.");
        }

        Console.WriteLine("Package consumer smoke test passed.");
    }
}
'@ | Set-Content -LiteralPath $program -Encoding utf8

    $restoreArguments = @(
        $consumerProject,
        '--configfile', $nugetConfig,
        '--disable-parallel'
    )
    if ($IgnoreFailedSources) {
        $restoreArguments += '--ignore-failed-sources'
    }

    & dotnet restore @restoreArguments
    if ($LASTEXITCODE -ne 0) {
        throw 'The clean consumer restore failed.'
    }

    & dotnet build $consumerProject --configuration Release --no-restore --nologo
    if ($LASTEXITCODE -ne 0) {
        throw 'The clean consumer build failed.'
    }

    $consumerDll = Join-Path $consumerRoot 'bin\Release\netcoreapp2.1\Consumer.dll'
    if ([String]::IsNullOrWhiteSpace($RuntimeRoot)) {
        throw 'RuntimeRoot must point to the installed .NET Core 2.1 runtime.'
    }

    $runtimeDotnet = Join-Path $RuntimeRoot 'dotnet.exe'
    if (-not (Test-Path -LiteralPath $runtimeDotnet)) {
        throw "The .NET Core 2.1 runtime host was not found at '$runtimeDotnet'."
    }

    $output = & $runtimeDotnet $consumerDll
    if ($LASTEXITCODE -ne 0 -or $output -notmatch 'Package consumer smoke test passed') {
        throw 'The clean consumer execution failed.'
    }

    Write-Host $output
}
finally {
    if (Test-Path -LiteralPath $consumerRoot) {
        Remove-Item -LiteralPath $consumerRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
