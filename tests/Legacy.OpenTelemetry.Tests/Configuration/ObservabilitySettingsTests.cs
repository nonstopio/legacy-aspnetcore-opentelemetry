namespace Legacy.OpenTelemetry.Core.Tests
{
    using Xunit;

    public sealed class ObservabilitySettingsTests
    {
        [Fact]
        public void Constructor_ProvidesSafeDefaults()
        {
            var settings = new ObservabilitySettings();

            Assert.False(settings.ExportEnabled);
            Assert.NotNull(settings.Otlp);
            Assert.NotNull(settings.Tracing);
            Assert.NotNull(settings.TracingExporter);
            Assert.NotNull(settings.LoggingExporter);
            Assert.Equal(1.0, settings.Tracing.SamplingRatio);
            Assert.Equal(2048, settings.TracingExporter.MaxQueueSize);
            Assert.Equal(5000, settings.TracingExporter.ScheduledDelayMilliseconds);
            Assert.Equal(30000, settings.TracingExporter.BatchProcessorExportTimeoutMilliseconds);
            Assert.Equal(512, settings.TracingExporter.MaxExportBatchSize);
            Assert.Equal(3, settings.TracingExporter.MaxRetryCount);
            Assert.Equal(25000, settings.TracingExporter.HttpExportOperationTimeoutMilliseconds);
            Assert.Equal(1000, settings.LoggingExporter.BatchSizeLimit);
            Assert.Equal(2000, settings.LoggingExporter.Period);
            Assert.Equal(25000, settings.LoggingExporter.QueueLimit);
            Assert.Equal(3, settings.LoggingExporter.MaxRetryCount);
            Assert.Equal(25000, settings.LoggingExporter.HttpExportOperationTimeoutMilliseconds);
        }

        [Fact]
        public void Properties_AreMutable()
        {
            var settings = new ObservabilitySettings
            {
                ServiceName = "service",
                ExportEnabled = true,
                Otlp = new OtlpSettings { Endpoint = "https://collector", Headers = "x=y", Environment = "test" },
                Tracing = new TracingSettings { SamplingRatio = 0.5 },
                TracingExporter = new TracingExporter { MaxQueueSize = 10 },
                LoggingExporter = new LoggingExporter { QueueLimit = 20 }
            };

            Assert.Equal("service", settings.ServiceName);
            Assert.True(settings.ExportEnabled);
            Assert.Equal("https://collector", settings.Otlp.Endpoint);
            Assert.Equal("x=y", settings.Otlp.Headers);
            Assert.Equal("test", settings.Otlp.Environment);
            Assert.Equal(0.5, settings.Tracing.SamplingRatio);
            Assert.Equal(10, settings.TracingExporter.MaxQueueSize);
            Assert.Equal(20, settings.LoggingExporter.QueueLimit);
        }
    }
}
