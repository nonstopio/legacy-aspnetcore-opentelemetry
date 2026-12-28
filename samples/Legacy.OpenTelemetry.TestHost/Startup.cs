namespace Legacy.OpenTelemetry.TestHost
{
    using System;
    using Legacy.OpenTelemetry;
    using Microsoft.AspNetCore.Builder;
    using Microsoft.AspNetCore.Hosting;
    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging;
    using Serilog;

    public sealed class Startup
    {
        private readonly LegacyOpenTelemetryBootstrap observability;

        public Startup(
            IConfiguration configuration,
            IHostingEnvironment environment)
        {
            this.observability = new LegacyOpenTelemetryBootstrap(
                configuration,
                environment);

            Log.Logger = new LoggerConfiguration()
                .Enrich.FromLogContext()
                .AddLegacyOpenTelemetry(
                    configuration,
                    environment.ApplicationName,
                    environment.EnvironmentName)
                .WriteTo.Console(
                    outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] " +
                        "(TraceId:{TraceId} SpanId:{SpanId} ParentSpanId:{ParentSpanId}) " +
                        "{Message:lj}{NewLine}{Exception}")
                .CreateLogger();
        }

        public void ConfigureServices(IServiceCollection services)
        {
            services.AddLegacyOpenTelemetry(this.observability);
            services.AddLogging(builder => builder.AddSerilog(dispose: true));
        }

        public void Configure(
            IApplicationBuilder app,
            ILogger<Startup> logger)
        {
            app.Run(async context =>
            {
                logger.LogInformation(
                    "Legacy OpenTelemetry test request received at {Path}",
                    context.Request.Path);

                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(
                    "{\"status\":\"ok\",\"message\":\"log and trace emitted\"}")
                    .ConfigureAwait(false);
            });

            app.WriteLegacyOpenTelemetryDiagnostics(logger);
        }
    }
}
