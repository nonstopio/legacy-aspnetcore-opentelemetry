# Legacy OpenTelemetry for .NET

Compatibility package for applications that must remain on ASP.NET Core 2.1
and the OpenTelemetry 1.0/RC2 dependency family. It exports traces and Serilog
logs using OTLP/HTTP JSON.

> [!WARNING]
> This project exists for legacy application maintenance. ASP.NET Core 2.1 and
> its related dependencies are out of support. This is a legacy compatibility
> package and is not recommended as a secure production baseline. New
> applications should use current supported .NET and official OpenTelemetry
> packages.

## Package

| Package | Purpose |
| --- | --- |
| `Legacy.OpenTelemetry` | Complete tracing, logging, configuration, and ASP.NET Core integration |

See [the package README](src/Legacy.OpenTelemetry/README.md) for configuration
and startup examples. A runnable legacy application is under
`samples/Legacy.OpenTelemetry.TestHost`.

See [CHANGELOG.md](CHANGELOG.md) for release history and
[RELEASING.md](RELEASING.md) for the package release process.

## Build

Install a current .NET SDK, then run:

```console
dotnet restore Legacy.OpenTelemetry.sln
dotnet build Legacy.OpenTelemetry.sln --configuration Release --no-restore
dotnet pack src/Legacy.OpenTelemetry/Legacy.OpenTelemetry.csproj --configuration Release --no-build
```

The package is written beneath `artifacts/packages/Release`.

## JSON dependency

The trace exporter and Serilog sink use `System.Text.Json` to produce OTLP/HTTP
JSON. The package does not provide `Newtonsoft.Json` transitively. Applications
whose own code uses Newtonsoft.Json must reference their required version
directly.

The package targets .NET Standard 2.0 and has been smoke-tested with the
included .NET Core 2.1 host. Current `System.Text.Json` tooling does not list
.NET Core 2.1 as a supported runtime, so the legacy-host compatibility test
must be repeated for dependency upgrades.

## Security and credentials

Never commit collector credentials. Use secret storage or environment variables
such as `Observability__Otlp__Headers`. Please report vulnerabilities according
to [SECURITY.md](SECURITY.md).

## Contributing

Bug reports and focused compatibility improvements are welcome. Read
[CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request.

## License

Licensed under the [MIT License](LICENSE).
