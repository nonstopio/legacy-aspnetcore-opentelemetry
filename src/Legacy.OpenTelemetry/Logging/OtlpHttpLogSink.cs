namespace Legacy.OpenTelemetry
{
    using global::OpenTelemetry;
    using Microsoft.Extensions.Configuration;
    using Polly;
    using Serilog.Debugging;
    using Serilog.Events;
    using Serilog.Sinks.PeriodicBatching;
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Net.Http.Headers;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;

    // Vendor-agnostic OTLP/HTTP JSON log sink.
    // Sends logs directly using an injected HttpClient.
    //
    // Trace/span correlation is captured by ActivityEnricher when the
    // LogEvent is created. This sink reads those values from the LogEvent
    // rather than relying on Activity.Current during asynchronous batch export.
    public class OtlpHttpLogSink : IBatchedLogEventSink, IDisposable
    {
        private const string TraceIdPropertyName = "TraceId";
        private const string SpanIdPropertyName = "SpanId";

        private readonly int maxRetryCount;
        private readonly TimeSpan httpExportOperationTimeout;
        private readonly IList<KeyValuePair<string, string>> otlpHeaders;

        private readonly HttpClient httpClient;
        private readonly IHttpClientFactory httpClientFactory;
        private readonly bool ownsHttpClient;
        private readonly Uri logsEndpoint;
        private readonly string serviceName;
        private readonly string serviceVersion;
        private readonly string hostName;
        private readonly string hostId;
        private readonly string deploymentEnvironment;
        private readonly Random jitterRandom = new Random();
        private readonly object jitterLock = new object();
        private readonly IAsyncPolicy<HttpResponseMessage> retryPolicy;

        private static long ToUnixTimeNanoseconds(DateTime utc)
        {
            return (utc.Ticks - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks) * 100L;
        }

        private long sentEventCount;
        private long droppedEventCount;
        private long droppedBatchCount;

        public OtlpHttpLogSink(Uri endpoint, string serviceName, string deploymentEnvironment, HttpClient httpClient, IConfiguration configuration)
            : this(
                endpoint,
                serviceName,
                deploymentEnvironment,
                GetSettings(configuration),
                httpClient,
                null,
                false)
        {
        }

        public OtlpHttpLogSink(
            Uri endpoint,
            string serviceName,
            string deploymentEnvironment,
            IConfiguration configuration)
            : this(
                endpoint,
                serviceName,
                deploymentEnvironment,
                GetSettings(configuration),
                new HttpClient(),
                null,
                true)
        {
        }

        public OtlpHttpLogSink(
            Uri endpoint,
            string serviceName,
            string deploymentEnvironment,
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration)
            : this(
                endpoint,
                serviceName,
                deploymentEnvironment,
                GetSettings(configuration),
                null,
                httpClientFactory,
                false)
        {
        }

        internal OtlpHttpLogSink(
            Uri endpoint,
            string serviceName,
            string deploymentEnvironment,
            ObservabilitySettings settings)
            : this(endpoint, serviceName, deploymentEnvironment, settings, new HttpClient(), null, true)
        {
        }

        internal OtlpHttpLogSink(
            Uri endpoint,
            string serviceName,
            string deploymentEnvironment,
            IHttpClientFactory httpClientFactory,
            ObservabilitySettings settings)
            : this(endpoint, serviceName, deploymentEnvironment, settings, null, httpClientFactory, false)
        {
        }

        private OtlpHttpLogSink(
            Uri endpoint,
            string serviceName,
            string deploymentEnvironment,
            ObservabilitySettings settings,
            HttpClient httpClient,
            IHttpClientFactory httpClientFactory,
            bool ownsHttpClient)
        {
            this.logsEndpoint = new Uri(endpoint, "v1/logs");
            this.serviceName = serviceName;
            this.serviceVersion = OtlpConfiguration.GetAssemblyVersion(
                typeof(OtlpHttpLogSink).Assembly.GetName().Version);
            this.hostName = Environment.MachineName;
            this.hostId = $"{this.hostName}-{Process.GetCurrentProcess().Id}";
            this.deploymentEnvironment = deploymentEnvironment;

            this.httpClient = httpClient;
            this.httpClientFactory = httpClientFactory;
            this.ownsHttpClient = ownsHttpClient;
            if (this.httpClient == null && this.httpClientFactory == null)
            {
                throw new ArgumentNullException(nameof(httpClient));
            }

            this.otlpHeaders = OtlpConfiguration.ParseHeaders(settings.Otlp?.Headers);
            this.maxRetryCount = settings.LoggingExporter.MaxRetryCount;
            this.httpExportOperationTimeout = TimeSpan.FromMilliseconds(
                settings.LoggingExporter.HttpExportOperationTimeoutMilliseconds);

            this.retryPolicy = Policy
                .Handle<HttpRequestException>()
                .Or<TaskCanceledException>()
                .OrResult<HttpResponseMessage>(response =>
                    response.StatusCode == HttpStatusCode.RequestTimeout ||
                    (int)response.StatusCode == 429 ||
                    (int)response.StatusCode >= 500)
                .WaitAndRetryAsync(
                    this.maxRetryCount,
                    this.GetRetryDelay,
                    (outcome, delay, retryAttempt, context) => outcome.Result?.Dispose());
        }

        private TimeSpan GetRetryDelay(int retryAttempt)
        {
            lock (this.jitterLock)
            {
                return OtlpRetryDelayCalculator.GetDelay(retryAttempt, this.jitterRandom);
            }
        }

        public long SentEventCount => Interlocked.Read(ref this.sentEventCount);

        public long DroppedEventCount => Interlocked.Read(ref this.droppedEventCount);

        public long DroppedBatchCount => Interlocked.Read(ref this.droppedBatchCount);

        public async Task EmitBatchAsync(IEnumerable<LogEvent> batch)
        {
            var events = GetEvents(batch);
            if (events.Count == 0)
            {
                return;
            }

            await SendBatchAsync(events).ConfigureAwait(false);
        }

        private static IList<LogEvent> GetEvents(IEnumerable<LogEvent> batch)
        {
            return batch as IList<LogEvent> ?? batch.ToList();
        }

        private async Task SendBatchAsync(IList<LogEvent> events)
        {
            var attemptCount = 0;
            try
            {
                var payload = this.BuildPayload(events);
                var client = this.httpClientFactory?.CreateClient(LegacyOpenTelemetryDefaults.OtlpHttpClientName)
                    ?? this.httpClient;
                using (var cts = new CancellationTokenSource(this.httpExportOperationTimeout))
                using (this.httpClientFactory == null ? null : client)
                using (SuppressInstrumentationScope.Begin())
                {
                    var policyResult = await this.retryPolicy.ExecuteAndCaptureAsync(
                    async ct =>
                    {
                        Interlocked.Increment(ref attemptCount);
                        using (var content = new ByteArrayContent(payload))
                        using (var request = new HttpRequestMessage(HttpMethod.Post, this.logsEndpoint))
                        {
                            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                            request.Content = content;
                            this.ApplyHeaders(request);
                            return await client.SendAsync(request, ct).ConfigureAwait(false);
                        }
                    }, cts.Token).ConfigureAwait(false);

                    this.RecordBatchResult(events, attemptCount, policyResult);
                }
            }
            catch (Exception ex)
            {
                this.DropBatch(events, attemptCount, null, ex);
            }
        }

        private void RecordBatchResult(
            IList<LogEvent> events,
            int attemptCount,
            PolicyResult<HttpResponseMessage> policyResult)
        {
            var response = policyResult.Result ?? policyResult.FinalHandledResult;
            try
            {
                if (policyResult.Outcome == OutcomeType.Successful && response != null && response.IsSuccessStatusCode)
                {
                    Interlocked.Add(ref this.sentEventCount, events.Count);
                    return;
                }

                this.DropBatch(events, attemptCount, response, policyResult.FinalException);
            }
            finally
            {
                response?.Dispose();
            }
        }

        public Task OnEmptyBatchAsync()
        {
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            if (this.ownsHttpClient)
            {
                this.httpClient.Dispose();
            }
        }

        private static ObservabilitySettings GetSettings(IConfiguration configuration)
        {
            return ObservabilitySettingsLoader.Load(configuration).Settings;
        }

        private void ApplyHeaders(HttpRequestMessage request)
        {
            foreach (var header in this.otlpHeaders)
            {
                if (!request.Headers.TryAddWithoutValidation(header.Key, header.Value))
                {
                    request.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }
        }

        private static string GetScalarStringProperty(
            LogEvent logEvent,
            string propertyName)
        {
            if (!logEvent.Properties.TryGetValue(
                    propertyName,
                    out var propertyValue))
            {
                return null;
            }

            return (propertyValue as ScalarValue)?.Value as string;
        }

        private static void WriteStringAttribute(
            Utf8JsonWriter writer,
            string key,
            string value)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("key");
            writer.WriteStringValue(key);
            writer.WritePropertyName("value");
            writer.WriteStartObject();
            writer.WritePropertyName("stringValue");
            writer.WriteStringValue(value);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        // Maps a Serilog property value to an OTLP AnyValue JSON shape, preserving the
        private static void WriteAnyValue(Utf8JsonWriter writer, LogEventPropertyValue value)
        {
            if (value is ScalarValue scalar)
            {
                WriteScalarAnyValue(writer, scalar.Value);
            }
            else if (value is SequenceValue sequence)
            {
                WriteSequenceValue(writer, sequence);
            }
            else if (value is StructureValue structure)
            {
                WriteStructureValue(writer, structure);
            }
            else if (value is DictionaryValue dictionary)
            {
                WriteDictionaryValue(writer, dictionary);
            }
            else
            {
                WriteRenderedValue(writer, value);
            }
        }

        private static void WriteSequenceValue(Utf8JsonWriter writer, SequenceValue sequence)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("arrayValue");
            writer.WriteStartObject();
            writer.WritePropertyName("values");
            writer.WriteStartArray();
            foreach (var element in sequence.Elements)
            {
                WriteAnyValue(writer, element);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        private static void WriteStructureValue(Utf8JsonWriter writer, StructureValue structure)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("kvlistValue");
            writer.WriteStartObject();
            writer.WritePropertyName("values");
            writer.WriteStartArray();
            foreach (var member in structure.Properties)
            {
                WriteKeyValue(writer, member.Name, member.Value);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        private static void WriteDictionaryValue(Utf8JsonWriter writer, DictionaryValue dictionary)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("kvlistValue");
            writer.WriteStartObject();
            writer.WritePropertyName("values");
            writer.WriteStartArray();
            foreach (var entry in dictionary.Elements)
            {
                var key = Convert.ToString(entry.Key.Value, CultureInfo.InvariantCulture);
                WriteKeyValue(writer, key, entry.Value);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        private static void WriteKeyValue(Utf8JsonWriter writer, string key, LogEventPropertyValue value)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("key");
            writer.WriteStringValue(key);
            writer.WritePropertyName("value");
            WriteAnyValue(
                writer,
                TelemetryRedactor.IsSensitiveKey(key)
                    ? new ScalarValue("[REDACTED]")
                    : value);
            writer.WriteEndObject();
        }

        private static void WriteRenderedValue(Utf8JsonWriter writer, LogEventPropertyValue value)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("stringValue");
            using (var invariantWriter = new StringWriter(CultureInfo.InvariantCulture))
            {
                value?.Render(invariantWriter, null, CultureInfo.InvariantCulture);
                writer.WriteStringValue(invariantWriter.ToString());
            }

            writer.WriteEndObject();
        }

        // Serilog-specific streaming OTLP AnyValue serialization for log properties.
        private static void WriteScalarAnyValue(Utf8JsonWriter writer, object rawValue)
        {
            writer.WriteStartObject();
            if (rawValue == null)
            {
                writer.WriteEndObject();
                return;
            }

            if (rawValue is bool boolValue)
            {
                writer.WritePropertyName("boolValue");
                writer.WriteBooleanValue(boolValue);
            }
            else if (OtlpScalarValueTypes.IsIntegral(rawValue))
            {
                WriteIntegralScalarValue(writer, rawValue);
            }
            else
            {
                WriteOtherScalarValue(writer, rawValue);
            }

            writer.WriteEndObject();
        }

        private static void WriteOtherScalarValue(Utf8JsonWriter writer, object rawValue)
        {
            if (rawValue is ulong ulongValue)
            {
                WriteUnsignedScalarValue(writer, ulongValue);
            }
            else if (OtlpScalarValueTypes.IsFloatingPoint(rawValue))
            {
                writer.WritePropertyName("doubleValue");
                WriteDoubleValue(writer, Convert.ToDouble(rawValue, CultureInfo.InvariantCulture));
            }
            else if (rawValue is DateTime dateTime)
            {
                WriteStringScalarValue(writer, dateTime.ToString("O", CultureInfo.InvariantCulture));
            }
            else if (rawValue is DateTimeOffset dateTimeOffset)
            {
                WriteStringScalarValue(writer, dateTimeOffset.ToString("O", CultureInfo.InvariantCulture));
            }
            else
            {
                WriteStringScalarValue(writer, TelemetryRedactor.RedactText(
                    Convert.ToString(rawValue, CultureInfo.InvariantCulture)));
            }
        }

        private static void WriteIntegralScalarValue(Utf8JsonWriter writer, object value)
        {
            writer.WritePropertyName("intValue");
            writer.WriteStringValue(
                Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
        }

        private static void WriteUnsignedScalarValue(Utf8JsonWriter writer, ulong value)
        {
            writer.WritePropertyName(value <= long.MaxValue ? "intValue" : "stringValue");
            writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void WriteStringScalarValue(Utf8JsonWriter writer, string value)
        {
            writer.WritePropertyName("stringValue");
            writer.WriteStringValue(value);
        }

        private static void WriteDoubleValue(Utf8JsonWriter writer, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
                return;
            }

            writer.WriteNumberValue(value);
        }

        private static int MapSeverity(LogEventLevel level)
        {
            switch (level)
            {
                case LogEventLevel.Verbose:
                    return 1;
                case LogEventLevel.Debug:
                    return 5;
                case LogEventLevel.Information:
                    return 9;
                case LogEventLevel.Warning:
                    return 13;
                case LogEventLevel.Error:
                    return 17;
                case LogEventLevel.Fatal:
                    return 21;
                default:
                    return 0;
            }
        }

        private void DropBatch(
            ICollection<LogEvent> events,
            int attemptCount,
            HttpResponseMessage response,
            Exception ex)
        {
            Interlocked.Increment(ref this.droppedBatchCount);
            Interlocked.Add(ref this.droppedEventCount, events.Count);
            var statusInfo = response != null
                ? $"{(int)response.StatusCode} {response.ReasonPhrase}"
                : "no response";
            SelfLog.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "OtlpHttpLogSink: dropping batch of {0} events after {1} retries ({2} total attempts): status={3} exception={4}",
                events.Count,
                Math.Max(0, attemptCount - 1),
                attemptCount,
                statusInfo,
                ex?.ToString() ?? "none"));
        }

        internal byte[] BuildPayload(IEnumerable<LogEvent> logEvents)
        {
            using (var memoryStream = new MemoryStream())
            using (var writer = new Utf8JsonWriter(memoryStream))
            {
                writer.WriteStartObject();
                writer.WritePropertyName("resourceLogs");
                writer.WriteStartArray();
                writer.WriteStartObject();

                // ---------------------------------------------------------
                // Resource
                // ---------------------------------------------------------
                writer.WritePropertyName("resource");
                writer.WriteStartObject();
                writer.WritePropertyName("attributes");
                writer.WriteStartArray();
                WriteStringAttribute(writer, "service.name", this.serviceName);
                WriteStringAttribute(writer, "service.version", this.serviceVersion);
                WriteStringAttribute(writer, "host.name", this.hostName);
                WriteStringAttribute(writer, "host.id", this.hostId);
                WriteStringAttribute(writer, "deployment.environment", this.deploymentEnvironment);
                writer.WriteEndArray();
                writer.WriteEndObject();

                // ---------------------------------------------------------
                // Scope logs
                // ---------------------------------------------------------
                writer.WritePropertyName("scopeLogs");
                writer.WriteStartArray();
                writer.WriteStartObject();
                writer.WritePropertyName("logRecords");
                writer.WriteStartArray();

                // ---------------------------------------------------------
                // Log records
                // ---------------------------------------------------------
                foreach (var logEvent in logEvents)
                {
                    this.WriteLogRecord(writer, logEvent);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
                writer.WriteEndArray();

                writer.WriteEndObject();
                writer.WriteEndArray();

                writer.WriteEndObject();

                writer.Flush();
                return memoryStream.ToArray();
            }
        }

        private void WriteLogRecord(
            Utf8JsonWriter writer,
            LogEvent logEvent)
        {
            var unixNano = ToUnixTimeNanoseconds(logEvent.Timestamp.UtcDateTime);

            var traceId =
                GetScalarStringProperty(
                    logEvent,
                    TraceIdPropertyName);

            var spanId =
                GetScalarStringProperty(
                    logEvent,
                    SpanIdPropertyName);

            writer.WriteStartObject();

            // -------------------------------------------------------------
            // Timestamp
            // -------------------------------------------------------------
            writer.WritePropertyName("timeUnixNano");
            writer.WriteStringValue(unixNano.ToString(CultureInfo.InvariantCulture));

            // -------------------------------------------------------------
            // Trace correlation
            //
            // These values were captured by ActivityEnricher when the
            // original LogEvent was created.
            // -------------------------------------------------------------
            if (!string.IsNullOrEmpty(traceId))
            {
                writer.WritePropertyName("traceId");
                writer.WriteStringValue(traceId);
            }

            if (!string.IsNullOrEmpty(spanId))
            {
                writer.WritePropertyName("spanId");
                writer.WriteStringValue(spanId);
            }

            // -------------------------------------------------------------
            // Severity
            // -------------------------------------------------------------
            writer.WritePropertyName("severityNumber");
            writer.WriteNumberValue(
                MapSeverity(logEvent.Level));

            writer.WritePropertyName("severityText");
            writer.WriteStringValue(
                logEvent.Level.ToString());

            // -------------------------------------------------------------
            // Body
            // -------------------------------------------------------------
            writer.WritePropertyName("body");
            writer.WriteStartObject();

            writer.WritePropertyName("stringValue");
            writer.WriteStringValue(
                TelemetryRedactor.RedactText(logEvent.RenderMessage(CultureInfo.InvariantCulture)));

            writer.WriteEndObject();

            // -------------------------------------------------------------
            // Attributes
            // -------------------------------------------------------------
            writer.WritePropertyName("attributes");
            writer.WriteStartArray();

            foreach (var property in logEvent.Properties)
            {
                writer.WriteStartObject();

                writer.WritePropertyName("key");
                writer.WriteStringValue(property.Key);

                writer.WritePropertyName("value");
                if (TelemetryRedactor.IsSensitiveKey(property.Key))
                {
                    WriteAnyValue(writer, new ScalarValue("[REDACTED]"));
                }
                else
                {
                    WriteAnyValue(writer, property.Value);
                }

                writer.WriteEndObject();
            }

            // -------------------------------------------------------------
            // Exception information
            // -------------------------------------------------------------
            if (logEvent.Exception != null)
            {
                WriteStringAttribute(
                    writer,
                    "exception.message",
                    TelemetryRedactor.RedactText(logEvent.Exception.Message));

                WriteStringAttribute(
                    writer,
                    "exception.stacktrace",
                    TelemetryRedactor.RedactText(logEvent.Exception.ToString()));
            }

            writer.WriteEndArray();

            writer.WriteEndObject();
        }

    }
}
