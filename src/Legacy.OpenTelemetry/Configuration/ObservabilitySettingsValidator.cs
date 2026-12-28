namespace Legacy.OpenTelemetry
{
    using System.Collections.Generic;

    internal static class ObservabilitySettingsValidator
    {
        public static ObservabilitySettingsValidationResult Validate(ObservabilitySettings settings)
        {
            var errors = new List<string>();
            var warnings = new List<string>();

            ValidateTracing(settings, errors, warnings);
            ValidateLogging(settings, errors);

            return new ObservabilitySettingsValidationResult(errors, warnings);
        }

        public static ObservabilitySettingsValidationResult ValidateTracing(ObservabilitySettings settings)
        {
            var errors = new List<string>();
            var warnings = new List<string>();

            ValidateTracing(settings, errors, warnings);

            return new ObservabilitySettingsValidationResult(errors, warnings);
        }

        public static ObservabilitySettingsValidationResult ValidateLogging(ObservabilitySettings settings)
        {
            var errors = new List<string>();

            ValidateLogging(settings, errors);

            return new ObservabilitySettingsValidationResult(errors, new List<string>());
        }

        private static void ValidateTracing(
            ObservabilitySettings settings,
            ICollection<string> errors,
            ICollection<string> warnings)
        {

            if (settings == null)
            {
                if (settings?.TracingExporter == null)
                {
                    errors.Add("Observability:TracingExporter must be configured.");
                }
                return;
            }

            if (settings.Tracing == null)
            {
                errors.Add("Observability:Tracing must be configured.");
            }

            if (settings.TracingExporter == null)
            {
                errors.Add("Observability:TracingExporter must be configured.");
            }
            else
            {
                ValidateTracingExporter(settings.TracingExporter, errors, warnings);
            }

        }

        private static void ValidateLogging(
            ObservabilitySettings settings,
            ICollection<string> errors)
        {
            if (settings?.LoggingExporter == null)
            {
                errors.Add("Observability:LoggingExporter must be configured.");
            }
            else
            {
                ValidateLoggingExporter(settings.LoggingExporter, errors);
            }

        }

        private static void ValidateTracingExporter(
            TracingExporter settings,
            ICollection<string> errors,
            ICollection<string> warnings)
        {
            AddPositiveValueError(errors, "Observability:TracingExporter:MaxQueueSize", settings.MaxQueueSize);
            AddPositiveValueError(errors, "Observability:TracingExporter:ScheduledDelayMilliseconds", settings.ScheduledDelayMilliseconds);
            AddPositiveValueError(errors, "Observability:TracingExporter:BatchProcessorExportTimeoutMilliseconds", settings.BatchProcessorExportTimeoutMilliseconds);
            AddPositiveValueError(errors, "Observability:TracingExporter:MaxExportBatchSize", settings.MaxExportBatchSize);
            AddRetryCountError(errors, "Observability:TracingExporter:MaxRetryCount", settings.MaxRetryCount);
            AddPositiveValueError(errors, "Observability:TracingExporter:HttpExportOperationTimeoutMilliseconds", settings.HttpExportOperationTimeoutMilliseconds);

            if (settings.MaxQueueSize > 0 &&
                settings.MaxExportBatchSize > settings.MaxQueueSize)
            {
                errors.Add("Observability:TracingExporter:MaxExportBatchSize must not exceed Observability:TracingExporter:MaxQueueSize.");
            }

            if (settings.HttpExportOperationTimeoutMilliseconds > 0 &&
                settings.BatchProcessorExportTimeoutMilliseconds > 0)
            {
                if (settings.HttpExportOperationTimeoutMilliseconds > settings.BatchProcessorExportTimeoutMilliseconds)
                {
                    errors.Add("Observability:TracingExporter:HttpExportOperationTimeoutMilliseconds must not exceed Observability:TracingExporter:BatchProcessorExportTimeoutMilliseconds.");
                }
                else if (settings.HttpExportOperationTimeoutMilliseconds == settings.BatchProcessorExportTimeoutMilliseconds)
                {
                    warnings.Add("Observability:TracingExporter:HttpExportOperationTimeoutMilliseconds equals Observability:TracingExporter:BatchProcessorExportTimeoutMilliseconds, leaving no timeout headroom for serialization and processor overhead.");
                }
            }

            AddRetryTimeoutError(
                errors,
                "Observability:TracingExporter",
                settings.MaxRetryCount,
                settings.HttpExportOperationTimeoutMilliseconds);
        }

        private static void ValidateLoggingExporter(
            LoggingExporter settings,
            ICollection<string> errors)
        {
            AddPositiveValueError(errors, "Observability:LoggingExporter:BatchSizeLimit", settings.BatchSizeLimit);
            AddPositiveValueError(errors, "Observability:LoggingExporter:Period", settings.Period);
            AddPositiveValueError(errors, "Observability:LoggingExporter:QueueLimit", settings.QueueLimit);
            AddRetryCountError(errors, "Observability:LoggingExporter:MaxRetryCount", settings.MaxRetryCount);
            AddPositiveValueError(errors, "Observability:LoggingExporter:HttpExportOperationTimeoutMilliseconds", settings.HttpExportOperationTimeoutMilliseconds);

            if (settings.QueueLimit > 0 && settings.BatchSizeLimit > settings.QueueLimit)
            {
                errors.Add("Observability:LoggingExporter:BatchSizeLimit must not exceed Observability:LoggingExporter:QueueLimit.");
            }

            AddRetryTimeoutError(
                errors,
                "Observability:LoggingExporter",
                settings.MaxRetryCount,
                settings.HttpExportOperationTimeoutMilliseconds);
        }

        private static void AddPositiveValueError(
            ICollection<string> errors,
            string configurationPath,
            int value)
        {
            if (value <= 0)
            {
                errors.Add($"{configurationPath} must be greater than zero; configured value is {value}.");
            }
        }

        private static void AddRetryCountError(
            ICollection<string> errors,
            string configurationPath,
            int value)
        {
            if (value < 0)
            {
                errors.Add($"{configurationPath} must be zero or greater; configured value is {value}.");
            }
        }

        private static void AddRetryTimeoutError(
            ICollection<string> errors,
            string configurationPath,
            int maxRetryCount,
            int timeoutMilliseconds)
        {
            if (maxRetryCount <= 0 || timeoutMilliseconds <= 0)
            {
                return;
            }

            if (!OtlpRetryDelayCalculator.TryGetMaximumCumulativeDelayMilliseconds(
                maxRetryCount,
                out var cumulativeDelayMilliseconds))
            {
                errors.Add($"{configurationPath}:MaxRetryCount produces a retry delay that cannot be represented safely.");
                return;
            }

            if (cumulativeDelayMilliseconds >= timeoutMilliseconds)
            {
                errors.Add($"{configurationPath}:HttpExportOperationTimeoutMilliseconds must exceed the maximum cumulative retry delay produced by {configurationPath}:MaxRetryCount.");
            }
        }
    }
}
