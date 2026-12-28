namespace Legacy.OpenTelemetry
{
    public class ObservabilitySettings
    {
        public string ServiceName { get; set; }

        public bool ExportEnabled { get; set; }

        public OtlpSettings Otlp { get; set; } = new OtlpSettings();

        public TracingSettings Tracing { get; set; } = new TracingSettings();

        public TracingExporter TracingExporter { get; set; } = new TracingExporter();

        public LoggingExporter LoggingExporter { get; set; } = new LoggingExporter();
    }

    public class OtlpSettings
    {
        public string Endpoint { get; set; }

        public string Headers { get; set; }

        public string Environment { get; set; }

        public bool AllowInsecureHttp { get; set; }
    }

    public class TracingSettings
    {
        public double SamplingRatio { get; set; } = 1.0;
    }

    public class TracingExporter
    {
        public int MaxQueueSize { get; set; } = 2_048;

        public int ScheduledDelayMilliseconds { get; set; } = 5_000;

        // Maximum time the OpenTelemetry batch processor allows an export to run.
        public int BatchProcessorExportTimeoutMilliseconds { get; set; } = 30_000;

        public int MaxExportBatchSize { get; set; } = 512;

        public int MaxRetryCount { get; set; } = 3;

        // Overall timeout for the custom exporter's HTTP request and retry operation.
        public int HttpExportOperationTimeoutMilliseconds { get; set; } = 25_000;
    }

    public class LoggingExporter
    {
        public int BatchSizeLimit { get; set; } = 1000;

        public int Period { get; set; } = 2_000;

        public int QueueLimit { get; set; } = 25_000;

        public int MaxRetryCount { get; set; } = 3;

        public int HttpExportOperationTimeoutMilliseconds { get; set; } = 25_000;
    }
}
