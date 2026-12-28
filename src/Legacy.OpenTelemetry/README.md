# Legacy.OpenTelemetry

Legacy OTLP/HTTP JSON tracing and Serilog log export for ASP.NET Core applications
that must remain on the OpenTelemetry 1.0/RC2 dependency family. This single
package contains the shared configuration, ASP.NET Core integration, trace
exporter, and Serilog sink.

> [!WARNING]
> This is a **legacy compatibility package** for applications that cannot yet
> migrate from ASP.NET Core 2.1. It is **not recommended as a secure production
> baseline**. ASP.NET Core 2.1 and several compatible dependencies are out of
> support and may have known security vulnerabilities. New applications should
> use current supported .NET and official OpenTelemetry packages.

ASP.NET Core tracing and Serilog logging are configured independently, so an
application can enable either or both capabilities.

## Startup integration

Keep one bootstrap instance across the legacy Startup phases:

```csharp
using Legacy.OpenTelemetry;

public class Startup
{
    private readonly LegacyOpenTelemetryBootstrap observability;

    public Startup(IConfiguration configuration, IHostingEnvironment environment)
    {
        this.observability = new LegacyOpenTelemetryBootstrap(configuration, environment);

        Log.Logger = new LoggerConfiguration()
            .Enrich.FromLogContext()
            .AddLegacyOpenTelemetry(
                configuration,
                environment.ApplicationName,
                environment.EnvironmentName)
            .WriteTo.Console()
            .CreateLogger();
    }

    public void ConfigureServices(IServiceCollection services)
    {
        services.AddLegacyOpenTelemetry(this.observability);
        services.AddLogging(builder => builder.AddSerilog(dispose: true));
    }

    public void Configure(IApplicationBuilder app, ILogger<Startup> logger)
    {
        // Register the rest of the middleware pipeline, including app.Run(...), first.
        app.WriteLegacyOpenTelemetryDiagnostics(logger);
    }
}
```

`WriteLegacyOpenTelemetryDiagnostics` writes its messages when ASP.NET Core
signals that the application has started, so the configured logging providers
are available.

`LegacyOpenTelemetryBootstrap` configures tracing only. The Serilog extension
independently creates and owns its batched OTLP log sink; disposing the Serilog
logger flushes and disposes that pipeline.

## Configuration

```json
{
  "Observability": {
    "ServiceName": "your-service-name",
    "ExportEnabled": false,
    "Otlp": {
      "Endpoint": "https://your-collector.example",
      "Headers": "Authorization=Bearer replace-from-secret-storage",
      "AllowInsecureHttp": false,
      "Environment": "development"
    },
    "Tracing": {
      "SamplingRatio": 1.0
    },
    "TracingExporter": {
      "MaxQueueSize": 2048,
      "ScheduledDelayMilliseconds": 5000,
      "BatchProcessorExportTimeoutMilliseconds": 30000,
      "MaxExportBatchSize": 512,
      "MaxRetryCount": 3,
      "HttpExportOperationTimeoutMilliseconds": 25000
    },
    "LoggingExporter": {
      "BatchSizeLimit": 1000,
      "Period": 2000,
      "QueueLimit": 25000,
      "MaxRetryCount": 3,
      "HttpExportOperationTimeoutMilliseconds": 25000
    }
  }
}
```

Do not commit collector credentials. Supply them through secret storage or an
environment variable:

```text
Observability__Otlp__Headers=Authorization=Bearer <token>
```

Header entries are comma-separated, split at the first `=`, and added without
validation. Raw commas cannot be used inside a value; encode them as `%2C`.
Header values are URL-decoded before being sent, so `X-Custom=a%2Cb` is sent as
`X-Custom: a,b`. Existing client headers are retained. Export is disabled
without blocking application startup when exporter settings are invalid.
Decoded header names or values containing control characters are ignored.

OTLP endpoints must use HTTPS. HTTP is accepted only when
`AllowInsecureHttp=true` and the application environment is `Development`.
This option is intended for local collectors only.

Known sensitive telemetry keys are redacted or omitted before export. Do not
place credentials in arbitrary log messages or custom telemetry attributes.

The exporter and sink sanitize query strings from exception and HTTP URL
attributes before export. See `SECURITY.md` for the documented limitation.
