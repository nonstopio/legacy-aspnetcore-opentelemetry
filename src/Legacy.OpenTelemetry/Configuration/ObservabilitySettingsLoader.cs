namespace Legacy.OpenTelemetry
{
    using Microsoft.Extensions.Configuration;
    using System.Collections.Generic;
    using System.Globalization;

    internal sealed class ObservabilitySettingsLoadResult
    {
        public ObservabilitySettingsLoadResult(ObservabilitySettings settings, IReadOnlyCollection<string> errors)
        {
            this.Settings = settings;
            this.Errors = errors;
        }

        public ObservabilitySettings Settings { get; }
        public IReadOnlyCollection<string> Errors { get; }
    }

    internal static class ObservabilitySettingsLoader
    {
        public static ObservabilitySettingsLoadResult Load(IConfiguration configuration)
        {
            var settings = new ObservabilitySettings();
            var errors = new List<string>();
            var section = configuration?.GetSection("Observability");
            if (section == null)
            {
                return new ObservabilitySettingsLoadResult(settings, errors);
            }

            settings.ServiceName = section["ServiceName"];
            settings.ExportEnabled = ReadBoolean(section, "ExportEnabled", settings.ExportEnabled, errors);

            var otlp = section.GetSection("Otlp");
            settings.Otlp.Endpoint = otlp["Endpoint"];
            settings.Otlp.Headers = otlp["Headers"];
            settings.Otlp.Environment = otlp["Environment"];
            settings.Otlp.AllowInsecureHttp = ReadBoolean(otlp, "AllowInsecureHttp", settings.Otlp.AllowInsecureHttp, errors);

            var tracing = section.GetSection("Tracing");
            settings.Tracing.SamplingRatio = ReadDouble(tracing, "SamplingRatio", settings.Tracing.SamplingRatio, errors);

            var tracingExporter = section.GetSection("TracingExporter");
            settings.TracingExporter.MaxQueueSize = ReadInt(tracingExporter, "MaxQueueSize", settings.TracingExporter.MaxQueueSize, errors);
            settings.TracingExporter.ScheduledDelayMilliseconds = ReadInt(tracingExporter, "ScheduledDelayMilliseconds", settings.TracingExporter.ScheduledDelayMilliseconds, errors);
            settings.TracingExporter.BatchProcessorExportTimeoutMilliseconds = ReadInt(tracingExporter, "BatchProcessorExportTimeoutMilliseconds", settings.TracingExporter.BatchProcessorExportTimeoutMilliseconds, errors);
            settings.TracingExporter.MaxExportBatchSize = ReadInt(tracingExporter, "MaxExportBatchSize", settings.TracingExporter.MaxExportBatchSize, errors);
            settings.TracingExporter.MaxRetryCount = ReadInt(tracingExporter, "MaxRetryCount", settings.TracingExporter.MaxRetryCount, errors);
            settings.TracingExporter.HttpExportOperationTimeoutMilliseconds = ReadInt(tracingExporter, "HttpExportOperationTimeoutMilliseconds", settings.TracingExporter.HttpExportOperationTimeoutMilliseconds, errors);

            var loggingExporter = section.GetSection("LoggingExporter");
            settings.LoggingExporter.BatchSizeLimit = ReadInt(loggingExporter, "BatchSizeLimit", settings.LoggingExporter.BatchSizeLimit, errors);
            settings.LoggingExporter.Period = ReadInt(loggingExporter, "Period", settings.LoggingExporter.Period, errors);
            settings.LoggingExporter.QueueLimit = ReadInt(loggingExporter, "QueueLimit", settings.LoggingExporter.QueueLimit, errors);
            settings.LoggingExporter.MaxRetryCount = ReadInt(loggingExporter, "MaxRetryCount", settings.LoggingExporter.MaxRetryCount, errors);
            settings.LoggingExporter.HttpExportOperationTimeoutMilliseconds = ReadInt(loggingExporter, "HttpExportOperationTimeoutMilliseconds", settings.LoggingExporter.HttpExportOperationTimeoutMilliseconds, errors);

            return new ObservabilitySettingsLoadResult(settings, errors);
        }

        private static bool ReadBoolean(IConfigurationSection section, string key, bool defaultValue, ICollection<string> errors)
        {
            var value = section?[key];
            bool result;
            if (value == null) return defaultValue;
            if (bool.TryParse(value, out result)) return result;
            errors.Add($"{section.Path}:{key} must be a valid boolean; configured value is '{value}'.");
            return defaultValue;
        }

        private static int ReadInt(IConfigurationSection section, string key, int defaultValue, ICollection<string> errors)
        {
            var value = section?[key];
            int result;
            if (value == null) return defaultValue;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result)) return result;
            errors.Add($"{section.Path}:{key} must be a valid integer; configured value is '{value}'.");
            return defaultValue;
        }

        private static double ReadDouble(IConfigurationSection section, string key, double defaultValue, ICollection<string> errors)
        {
            var value = section?[key];
            double result;
            if (value == null) return defaultValue;
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result)) return result;
            errors.Add($"{section.Path}:{key} must be a valid number; configured value is '{value}'.");
            return defaultValue;
        }
    }
}
