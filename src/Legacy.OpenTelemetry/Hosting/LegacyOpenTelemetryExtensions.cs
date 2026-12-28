namespace Legacy.OpenTelemetry
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Net.Http;
    using Microsoft.AspNetCore.Builder;
    using Microsoft.AspNetCore.Hosting;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging;
    using Microsoft.Extensions.Options;
    using global::OpenTelemetry.Resources;
    using global::OpenTelemetry.Trace;

    public static class LegacyOpenTelemetryExtensions
    {
        public static IServiceCollection AddLegacyOpenTelemetry(
            this IServiceCollection services,
            LegacyOpenTelemetryBootstrap bootstrap)
        {
            if (services == null)
            {
                throw new ArgumentNullException(nameof(services));
            }

            if (bootstrap == null)
            {
                throw new ArgumentNullException(nameof(bootstrap));
            }

            var configuration = bootstrap.Configuration;
            var environment = bootstrap.Environment;
            var settings = configuration
                .GetSection("Observability")
                .Get<ObservabilitySettings>() ?? new ObservabilitySettings();
            var endpoint = GetEndpoint(environment, settings);
            var validationResult = ObservabilitySettingsValidator.ValidateTracing(settings);

            services.Configure<ObservabilitySettings>(configuration.GetSection("Observability"));
            services.AddSingleton(validationResult);
            services.AddSingleton(bootstrap);

            services.AddHttpClient(LegacyOpenTelemetryDefaults.OtlpHttpClientName, client =>
                ConfigureHttpClient(client, endpoint, settings.Otlp.Headers));

            var samplingRatio = GetValidSamplingRatio(settings.Tracing.SamplingRatio);
            var serviceName = GetServiceName(settings, environment);

            services.AddOpenTelemetryTracing((serviceProvider, builder) =>
                ConfigureTracing(
                    serviceProvider,
                    builder,
                    environment,
                    settings,
                    endpoint,
                    validationResult,
                    samplingRatio,
                    serviceName));

            return services;
        }

        public static IApplicationBuilder WriteLegacyOpenTelemetryDiagnostics(
            this IApplicationBuilder app,
            Microsoft.Extensions.Logging.ILogger logger)
        {
            if (app == null)
            {
                throw new ArgumentNullException(nameof(app));
            }

            if (logger == null)
            {
                throw new ArgumentNullException(nameof(logger));
            }

            var applicationLifetime = app.ApplicationServices
                .GetRequiredService<IApplicationLifetime>();

            applicationLifetime.ApplicationStarted.Register(() =>
                WriteDiagnosticsOnApplicationStarted(app, logger));

            return app;
        }

        internal static Uri TryParseEndpoint(string endpoint) => OtlpConfiguration.TryParseEndpoint(endpoint);

        private static Uri GetEndpoint(
            Microsoft.AspNetCore.Hosting.IHostingEnvironment environment,
            ObservabilitySettings settings)
        {
            var allowInsecureHttp = environment.IsDevelopment() && settings.Otlp.AllowInsecureHttp;
            return OtlpConfiguration.TryParseEndpoint(settings.Otlp.Endpoint, allowInsecureHttp);
        }

        private static string GetServiceName(
            ObservabilitySettings settings,
            Microsoft.AspNetCore.Hosting.IHostingEnvironment environment)
        {
            return settings.ServiceName ?? environment.ApplicationName ?? "Legacy.OpenTelemetry";
        }

        private static void ConfigureHttpClient(
            HttpClient client,
            Uri endpoint,
            string headers)
        {
            if (endpoint != null)
            {
                client.BaseAddress = endpoint;
            }

            OtlpConfiguration.ConfigureHeaders(client, headers);
        }

        private static void ConfigureTracing(
            IServiceProvider serviceProvider,
            TracerProviderBuilder builder,
            Microsoft.AspNetCore.Hosting.IHostingEnvironment environment,
            ObservabilitySettings settings,
            Uri endpoint,
            ObservabilitySettingsValidationResult validationResult,
            double samplingRatio,
            string serviceName)
        {
            var sampler = GetSampler(environment, samplingRatio);
            var serviceVersion = OtlpConfiguration.GetAssemblyVersion(
                typeof(LegacyOpenTelemetryExtensions).Assembly.GetName().Version);
            var hostName = Environment.MachineName;
            var hostId = $"{hostName}-{Process.GetCurrentProcess().Id}";
            var deploymentEnvironment = settings.Otlp.Environment ?? environment.EnvironmentName;

            ConfigureTracingBuilder(
                builder,
                sampler,
                serviceName,
                serviceVersion,
                hostName,
                hostId,
                deploymentEnvironment);
            AddExporterIfEnabled(
                serviceProvider,
                builder,
                settings,
                endpoint,
                validationResult,
                serviceName,
                deploymentEnvironment);
        }

        private static Sampler GetSampler(
            Microsoft.AspNetCore.Hosting.IHostingEnvironment environment,
            double samplingRatio)
        {
            return environment.IsDevelopment()
                ? (Sampler)new AlwaysOnSampler()
                : new ParentBasedSampler(new TraceIdRatioBasedSampler(samplingRatio));
        }

        private static void ConfigureTracingBuilder(
            TracerProviderBuilder builder,
            Sampler sampler,
            string serviceName,
            string serviceVersion,
            string hostName,
            string hostId,
            string deploymentEnvironment)
        {
            builder
                .SetSampler(sampler)
                .SetResourceBuilder(ResourceBuilder.CreateDefault().AddService(
                    serviceName: serviceName,
                    serviceVersion: serviceVersion)
                        .AddAttributes(new Dictionary<string, object>
                        {
                            ["host.name"] = hostName,
                            ["host.id"] = hostId,
                            ["deployment.environment"] = deploymentEnvironment
                        }))
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddSqlClientInstrumentation();
        }

        private static void AddExporterIfEnabled(
            IServiceProvider serviceProvider,
            TracerProviderBuilder builder,
            ObservabilitySettings settings,
            Uri endpoint,
            ObservabilitySettingsValidationResult validationResult,
            string serviceName,
            string deploymentEnvironment)
        {
            if (settings.ExportEnabled && endpoint != null && validationResult.IsValid)
            {
                builder.AddProcessor(new global::OpenTelemetry.BatchActivityExportProcessor(
                    exporter: new OtlpHttpTraceExporter(
                        endpoint,
                        serviceName,
                        deploymentEnvironment,
                        serviceProvider.GetRequiredService<IHttpClientFactory>(),
                        settings),
                    maxQueueSize: settings.TracingExporter.MaxQueueSize,
                    scheduledDelayMilliseconds: settings.TracingExporter.ScheduledDelayMilliseconds,
                    exporterTimeoutMilliseconds: settings.TracingExporter.BatchProcessorExportTimeoutMilliseconds,
                    maxExportBatchSize: settings.TracingExporter.MaxExportBatchSize));
            }
        }

        private static double GetValidSamplingRatio(double samplingRatio)
        {
            if (double.IsNaN(samplingRatio) || double.IsInfinity(samplingRatio))
            {
                return 1.0;
            }

            return Math.Max(0.0, Math.Min(1.0, samplingRatio));
        }

        private static void WriteDiagnostics(
            Microsoft.Extensions.Logging.ILogger logger,
            ObservabilitySettings settings,
            Uri endpoint,
            ObservabilitySettingsValidationResult validationResult)
        {
            switch (GetDiagnosticsState(settings, endpoint, validationResult))
            {
                case DiagnosticsState.ExportDisabled:
                    logger.LogInformation("OpenTelemetry export disabled");
                    return;
                case DiagnosticsState.InvalidConfiguration:
                    logger.LogWarning(
                        "OTLP trace export disabled because exporter configuration is invalid: {ValidationErrors}",
                        string.Join(" ", validationResult.Errors));
                    return;
                case DiagnosticsState.InvalidEndpoint:
                    logger.LogWarning("Invalid OTLP endpoint configured");
                    return;
                default:
                    WriteEnabledDiagnostics(logger, settings, endpoint, validationResult);
                    return;
            }
        }

        private static void WriteDiagnosticsOnApplicationStarted(
            IApplicationBuilder app,
            Microsoft.Extensions.Logging.ILogger logger)
        {
            var settings = app.ApplicationServices
                .GetRequiredService<IOptions<ObservabilitySettings>>()
                .Value;
            var bootstrap = app.ApplicationServices
                .GetService<LegacyOpenTelemetryBootstrap>();
            var endpoint = OtlpConfiguration.TryParseEndpoint(
                settings.Otlp?.Endpoint,
                (bootstrap == null ? false : bootstrap.Environment.IsDevelopment()) &&
                settings.Otlp?.AllowInsecureHttp == true);
            var validationResult = app.ApplicationServices
                .GetService<ObservabilitySettingsValidationResult>()
                ?? ObservabilitySettingsValidator.ValidateTracing(settings);

            WriteDiagnostics(logger, settings, endpoint, validationResult);
        }

        private static DiagnosticsState GetDiagnosticsState(
            ObservabilitySettings settings,
            Uri endpoint,
            ObservabilitySettingsValidationResult validationResult)
        {
            if (!settings.ExportEnabled)
            {
                return DiagnosticsState.ExportDisabled;
            }

            if (!validationResult.IsValid)
            {
                return DiagnosticsState.InvalidConfiguration;
            }

            return endpoint == null
                ? DiagnosticsState.InvalidEndpoint
                : DiagnosticsState.Enabled;
        }

        private static void WriteEnabledDiagnostics(
            Microsoft.Extensions.Logging.ILogger logger,
            ObservabilitySettings settings,
            Uri endpoint,
            ObservabilitySettingsValidationResult validationResult)
        {
            logger.LogInformation("OpenTelemetry tracing enabled. Endpoint: {Endpoint}", endpoint);
            foreach (var warning in validationResult.Warnings)
            {
                logger.LogWarning("OpenTelemetry exporter configuration warning: {ValidationWarning}", warning);
            }

            WriteSamplingDiagnostics(logger, settings.Tracing.SamplingRatio);
        }

        private static void WriteSamplingDiagnostics(
            Microsoft.Extensions.Logging.ILogger logger,
            double configuredSamplingRatio)
        {
            var effectiveSamplingRatio = GetValidSamplingRatio(configuredSamplingRatio);
            if (IsSamplingRatioOutOfRange(configuredSamplingRatio))
            {
                logger.LogWarning(
                    "OpenTelemetry sampling ratio {ConfiguredSamplingRatio} was outside the range 0.0 to 1.0 and was clamped to {EffectiveSamplingRatio}.",
                    configuredSamplingRatio,
                    effectiveSamplingRatio);
            }
            else
            {
                logger.LogInformation("OpenTelemetry sampling ratio: {SamplingRatio}", effectiveSamplingRatio);
            }
        }

        private static bool IsSamplingRatioOutOfRange(double samplingRatio)
        {
            return double.IsNaN(samplingRatio) ||
                double.IsInfinity(samplingRatio) ||
                samplingRatio < 0.0 ||
                samplingRatio > 1.0;
        }

        private enum DiagnosticsState
        {
            ExportDisabled,
            InvalidConfiguration,
            InvalidEndpoint,
            Enabled
        }
    }
}
