namespace Legacy.OpenTelemetry
{
    using System;
    using Microsoft.Extensions.Configuration;
    using Serilog;
    using Serilog.Sinks.PeriodicBatching;

    public static class LegacyOpenTelemetrySerilogExtensions
    {
        public static LoggerConfiguration AddLegacyOpenTelemetry(
            this LoggerConfiguration loggerConfiguration,
            IConfiguration configuration,
            string applicationName = null,
            string environmentName = null)
        {
            if (loggerConfiguration == null)
            {
                throw new ArgumentNullException(nameof(loggerConfiguration));
            }

            if (configuration == null)
            {
                throw new ArgumentNullException(nameof(configuration));
            }

            var enrichedConfiguration = loggerConfiguration.Enrich.With<ActivityEnricher>();
            var settings = configuration
                .GetSection("Observability")
                .Get<ObservabilitySettings>() ?? new ObservabilitySettings();
            var validationResult = ObservabilitySettingsValidator.ValidateLogging(settings);
            var endpoint = GetEndpoint(environmentName, settings);

            if (ShouldSkipExport(settings, endpoint, validationResult))
            {
                return enrichedConfiguration;
            }

            return AddSink(enrichedConfiguration, endpoint, settings, applicationName, environmentName);
        }

        internal static Uri TryParseEndpoint(string endpoint) => OtlpConfiguration.TryParseEndpoint(endpoint);

        private static Uri GetEndpoint(string environmentName, ObservabilitySettings settings)
        {
            var allowInsecureHttp = string.Equals(
                environmentName,
                "Development",
                StringComparison.OrdinalIgnoreCase) && settings.Otlp.AllowInsecureHttp;
            return OtlpConfiguration.TryParseEndpoint(settings.Otlp.Endpoint, allowInsecureHttp);
        }

        private static bool ShouldSkipExport(
            ObservabilitySettings settings,
            Uri endpoint,
            ObservabilitySettingsValidationResult validationResult)
        {
            return !settings.ExportEnabled || endpoint == null || !validationResult.IsValid;
        }

        private static LoggerConfiguration AddSink(
            LoggerConfiguration loggerConfiguration,
            Uri endpoint,
            ObservabilitySettings settings,
            string applicationName,
            string environmentName)
        {
            var sink = new OtlpHttpLogSink(
                endpoint,
                settings.ServiceName ?? applicationName ?? "Legacy.OpenTelemetry",
                settings.Otlp.Environment ?? environmentName ?? "unknown",
                settings);

            return loggerConfiguration.WriteTo.Sink(new PeriodicBatchingSink(
                sink,
                new PeriodicBatchingSinkOptions
                {
                    BatchSizeLimit = settings.LoggingExporter.BatchSizeLimit,
                    Period = TimeSpan.FromMilliseconds(settings.LoggingExporter.Period),
                    QueueLimit = settings.LoggingExporter.QueueLimit
                }));
        }

    }
}
