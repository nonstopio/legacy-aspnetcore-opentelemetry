namespace Legacy.OpenTelemetry.Core.Tests
{
    using Xunit;

    public sealed class ObservabilitySettingsValidatorTests
    {
        [Fact]
        public void Validate_DefaultSettingsAreValid()
        {
            var result = ObservabilitySettingsValidator.Validate(new ObservabilitySettings());

            Assert.True(result.IsValid);
            Assert.Empty(result.Errors);
            Assert.Empty(result.Warnings);
        }

        [Fact]
        public void Validate_NullSettingsReportsBothSections()
        {
            var result = ObservabilitySettingsValidator.Validate(null);

            Assert.False(result.IsValid);
            Assert.Equal(2, result.Errors.Count);
            Assert.Contains(result.Errors, error => error.Contains("TracingExporter"));
            Assert.Contains(result.Errors, error => error.Contains("LoggingExporter"));
        }

        [Fact]
        public void ValidateTracing_NullSettingsReportsTracingExporter()
        {
            var result = ObservabilitySettingsValidator.ValidateTracing(null);

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, error => error.Contains("TracingExporter must be configured"));
        }

        [Fact]
        public void ValidateTracing_MissingTracingSectionReportsError()
        {
            var settings = new ObservabilitySettings
            {
                Tracing = null
            };

            var result = ObservabilitySettingsValidator.ValidateTracing(settings);

            Assert.Contains(result.Errors, error => error.Contains("Tracing must be configured"));
        }

        [Fact]
        public void ValidateTracing_MissingTracingExporterReportsError()
        {
            var settings = new ObservabilitySettings
            {
                TracingExporter = null
            };

            var result = ObservabilitySettingsValidator.ValidateTracing(settings);

            Assert.Contains(result.Errors, error => error.Contains("TracingExporter must be configured"));
        }

        [Fact]
        public void ValidateTracing_ReportsAllInvalidValuesAndRelationships()
        {
            var settings = new ObservabilitySettings
            {
                TracingExporter = new TracingExporter
                {
                    MaxQueueSize = 1,
                    ScheduledDelayMilliseconds = 0,
                    BatchProcessorExportTimeoutMilliseconds = 1000,
                    MaxExportBatchSize = 2,
                    MaxRetryCount = -1,
                    HttpExportOperationTimeoutMilliseconds = 1001
                }
            };

            var result = ObservabilitySettingsValidator.ValidateTracing(settings);

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, error => error.Contains("ScheduledDelayMilliseconds"));
            Assert.Contains(result.Errors, error => error.Contains("MaxExportBatchSize must not exceed"));
            Assert.Contains(result.Errors, error => error.Contains("MaxRetryCount"));
            Assert.Contains(result.Errors, error => error.Contains("must not exceed Observability:TracingExporter:BatchProcessor"));
        }

        [Fact]
        public void ValidateTracing_ReportsEqualTimeoutWarning()
        {
            var settings = new ObservabilitySettings();
            settings.TracingExporter.HttpExportOperationTimeoutMilliseconds = 30000;

            var result = ObservabilitySettingsValidator.ValidateTracing(settings);

            Assert.True(result.IsValid);
            Assert.Contains(result.Warnings, warning => warning.Contains("no timeout headroom"));
        }

        [Fact]
        public void ValidateTracing_CoversNonPositiveQueueAndTimeoutRelationships()
        {
            var settings = new ObservabilitySettings
            {
                TracingExporter = new TracingExporter
                {
                    MaxQueueSize = 0,
                    MaxExportBatchSize = 1,
                    BatchProcessorExportTimeoutMilliseconds = 0,
                    HttpExportOperationTimeoutMilliseconds = 1
                }
            };

            var result = ObservabilitySettingsValidator.ValidateTracing(settings);

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, error => error.Contains("MaxQueueSize"));
            Assert.Contains(result.Errors, error => error.Contains("BatchProcessorExportTimeoutMilliseconds"));

            settings.TracingExporter.HttpExportOperationTimeoutMilliseconds = 0;
            settings.TracingExporter.BatchProcessorExportTimeoutMilliseconds = 1;

            result = ObservabilitySettingsValidator.ValidateTracing(settings);

            Assert.False(result.IsValid);
        }

        [Fact]
        public void ValidateLogging_ReportsInvalidValuesAndRelationships()
        {
            var settings = new ObservabilitySettings
            {
                LoggingExporter = new LoggingExporter
                {
                    BatchSizeLimit = 11,
                    QueueLimit = 10,
                    Period = 0,
                    MaxRetryCount = -1,
                    HttpExportOperationTimeoutMilliseconds = 0
                }
            };

            var result = ObservabilitySettingsValidator.ValidateLogging(settings);

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, error => error.Contains("Period"));
            Assert.Contains(result.Errors, error => error.Contains("MaxRetryCount"));
            Assert.Contains(result.Errors, error => error.Contains("BatchSizeLimit must not exceed"));
            Assert.Contains(result.Errors, error => error.Contains("HttpExportOperationTimeoutMilliseconds"));
        }

        [Fact]
        public void ValidateLogging_CoversNonPositiveQueueRelationship()
        {
            var settings = new ObservabilitySettings
            {
                LoggingExporter = new LoggingExporter
                {
                    BatchSizeLimit = 1,
                    QueueLimit = 0
                }
            };

            var result = ObservabilitySettingsValidator.ValidateLogging(settings);

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, error => error.Contains("QueueLimit"));
        }

        [Fact]
        public void Validate_RejectsRetryDelayThatConsumesTimeout()
        {
            var settings = new ObservabilitySettings();
            settings.TracingExporter.MaxRetryCount = 3;
            settings.TracingExporter.HttpExportOperationTimeoutMilliseconds = 3397;

            var result = ObservabilitySettingsValidator.ValidateTracing(settings);

            Assert.Contains(result.Errors, error => error.Contains("must exceed the maximum cumulative retry delay"));
        }

        [Fact]
        public void Validate_RejectsUnrepresentableRetryDelay()
        {
            var settings = new ObservabilitySettings();
            settings.LoggingExporter.MaxRetryCount = 100;
            settings.LoggingExporter.HttpExportOperationTimeoutMilliseconds = int.MaxValue;

            var result = ObservabilitySettingsValidator.ValidateLogging(settings);

            Assert.Contains(result.Errors, error => error.Contains("cannot be represented safely"));
        }
    }
}
