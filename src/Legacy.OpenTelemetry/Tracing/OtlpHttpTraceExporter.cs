namespace Legacy.OpenTelemetry
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Net;
    using System.Net.Http;
    using System.Net.Http.Headers;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;
    using Microsoft.Extensions.Configuration;
    using global::OpenTelemetry;
    using global::OpenTelemetry.Trace;
    using Polly;

    // Vendor-agnostic OTLP/HTTP JSON trace exporter with a custom JSON payload.
    
    // The host uses IHttpClientFactory so handlers can rotate and refresh DNS. The original
    // constructor remains available for package consumers and owns its long-lived client.
    public class OtlpHttpTraceExporter : BaseExporter<Activity>
    {
        private readonly int maxRetryCount;
        private readonly TimeSpan httpExportOperationTimeout;

        private readonly HttpClient httpClient;
        private readonly IHttpClientFactory httpClientFactory;
        private readonly Uri tracesEndpoint;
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

        public OtlpHttpTraceExporter(Uri endpoint, string serviceName, string deploymentEnvironment, IConfiguration configuration)
            : this(
                endpoint,
                serviceName,
                deploymentEnvironment,
                GetSettings(configuration),
                new HttpClient(),
                null)
        {
        }

        public OtlpHttpTraceExporter(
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
                httpClientFactory)
        {
        }

        internal OtlpHttpTraceExporter(
            Uri endpoint,
            string serviceName,
            string deploymentEnvironment,
            IHttpClientFactory httpClientFactory,
            ObservabilitySettings settings)
            : this(endpoint, serviceName, deploymentEnvironment, settings, null, httpClientFactory)
        {
        }

        private OtlpHttpTraceExporter(
            Uri endpoint,
            string serviceName,
            string deploymentEnvironment,
            ObservabilitySettings settings,
            HttpClient httpClient,
            IHttpClientFactory httpClientFactory)
        {
            this.tracesEndpoint = new Uri(endpoint, "v1/traces");
            this.serviceName = serviceName;
            this.serviceVersion = OtlpConfiguration.GetAssemblyVersion(
                typeof(OtlpHttpTraceExporter).Assembly.GetName().Version);
            this.hostName = Environment.MachineName;
            this.hostId = $"{this.hostName}-{Process.GetCurrentProcess().Id}";
            this.deploymentEnvironment = deploymentEnvironment;

            this.httpClient = httpClient;
            if (httpClientFactory == null && httpClient == null)
            {
                throw new ArgumentNullException(nameof(httpClientFactory));
            }

            this.httpClientFactory = httpClientFactory;

            this.maxRetryCount = settings.TracingExporter.MaxRetryCount;
            this.httpExportOperationTimeout = TimeSpan.FromMilliseconds(
                settings.TracingExporter.HttpExportOperationTimeoutMilliseconds);

            if (this.httpClient != null)
            {
                OtlpConfiguration.ConfigureHeaders(this.httpClient, settings.Otlp.Headers);
            }

            this.retryPolicy = Policy
                .Handle<HttpRequestException>()
                .Or<TaskCanceledException>()
                .OrResult<HttpResponseMessage>(r =>
                    r.StatusCode == HttpStatusCode.RequestTimeout ||
                    (int)r.StatusCode == 429 ||
                    (int)r.StatusCode >= 500)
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

        public override ExportResult Export(in Batch<Activity> batch)
        {
            var batchCopy = batch;
            return this.ExportBatch(activities =>
            {
                foreach (var activity in batchCopy)
                {
                    activities.Add(activity);
                }
            });
        }

        internal ExportResult ExportBatch(Action<IList<Activity>> populateActivities)
        {
            var activities = new List<Activity>();
            try
            {
                populateActivities(activities);

                return this.ExportActivities(activities);
            }
            catch (Exception)
            {
                return ExportResult.Failure;
            }
        }

        internal ExportResult ExportActivities(IList<Activity> activities)
        {
            try
            {
                if (activities == null)
                {
                    throw new ArgumentNullException(nameof(activities));
                }

                if (activities.Count == 0)
                {
                    return ExportResult.Success;
                }

                var payload = this.BuildPayload(activities);
                var success = this.PostPayloadAsync(payload).GetAwaiter().GetResult();
                return success ? ExportResult.Success : ExportResult.Failure;
            }
            catch (Exception)
            {
                return ExportResult.Failure;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                this.httpClient?.Dispose();
            }

            base.Dispose(disposing);
        }

        private static ObservabilitySettings GetSettings(IConfiguration configuration)
        {
            return ObservabilitySettingsLoader.Load(configuration).Settings;
        }

        private static int MapKind(ActivityKind kind)
        {
            switch (kind)
            {
                case ActivityKind.Server:
                    return 2;
                case ActivityKind.Client:
                    return 3;
                case ActivityKind.Producer:
                    return 4;
                case ActivityKind.Consumer:
                    return 5;
                case ActivityKind.Internal:
                default:
                    return 1;
            }
        }

        private static int MapStatusCode(StatusCode statusCode)
        {
            switch (statusCode)
            {
                case StatusCode.Ok:
                    return 1;
                case StatusCode.Error:
                    return 2;
                case StatusCode.Unset:
                default:
                    return 0;
            }
        }

        private async Task<bool> PostPayloadAsync(byte[] payload)
        {
            var client = GetHttpClient();
            using (var cts = new CancellationTokenSource(this.httpExportOperationTimeout))
            using (this.httpClientFactory == null ? null : client)
            using (SuppressInstrumentationScope.Begin())
            {
                var policyResult = await ExecutePostAsync(client, payload, cts.Token).ConfigureAwait(false);
                return HandlePostResult(policyResult);
            }
        }

        private HttpClient GetHttpClient()
        {
            return this.httpClientFactory?.CreateClient(LegacyOpenTelemetryDefaults.OtlpHttpClientName)
                ?? this.httpClient;
        }

        private async Task<PolicyResult<HttpResponseMessage>> ExecutePostAsync(
            HttpClient client,
            byte[] payload,
            CancellationToken cancellationToken)
        {
            return await this.retryPolicy.ExecuteAndCaptureAsync(
                async ct =>
                {
                    using (var content = new ByteArrayContent(payload))
                    {
                        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                        return await client.PostAsync(this.tracesEndpoint, content, ct).ConfigureAwait(false);
                    }
                }, cancellationToken).ConfigureAwait(false);
        }

        private static bool HandlePostResult(PolicyResult<HttpResponseMessage> policyResult)
        {
            var response = policyResult.Result ?? policyResult.FinalHandledResult;
            if (policyResult.Outcome == OutcomeType.Successful && response != null && response.IsSuccessStatusCode)
            {
                response.Dispose();
                return true;
            }

            response?.Dispose();
            return false;
        }

        internal byte[] BuildPayload(IList<Activity> activities)
        {
            using (var memoryStream = new MemoryStream())
            using (var writer = new Utf8JsonWriter(memoryStream))
            {
                writer.WriteStartObject();
                writer.WritePropertyName("resourceSpans");
                writer.WriteStartArray();
                writer.WriteStartObject();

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

                writer.WritePropertyName("scopeSpans");
                writer.WriteStartArray();
                writer.WriteStartObject();
                writer.WritePropertyName("spans");
                writer.WriteStartArray();
                foreach (var activity in activities)
                {
                    WriteSpan(writer, activity);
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

        private void WriteSpan(Utf8JsonWriter writer, Activity activity)
        {
            var startUnixNano = ToUnixTimeNanoseconds(activity.StartTimeUtc);
            var endUnixNano = ToUnixTimeNanoseconds(activity.StartTimeUtc + activity.Duration);
            writer.WriteStartObject();
            WriteSpanIdentity(writer, activity);
            WriteSpanTiming(writer, activity, startUnixNano, endUnixNano);
            WriteSpanAttributes(writer, activity);
            WriteSpanEvents(writer, activity);
            WriteSpanLinks(writer, activity);
            WriteSpanStatus(writer, activity);
            writer.WriteEndObject();
        }

        private static void WriteSpanIdentity(Utf8JsonWriter writer, Activity activity)
        {
            writer.WritePropertyName("traceId");
            writer.WriteStringValue(activity.TraceId.ToHexString());
            writer.WritePropertyName("spanId");
            writer.WriteStringValue(activity.SpanId.ToHexString());
            writer.WritePropertyName("flags");
            writer.WriteNumberValue((uint)activity.ActivityTraceFlags);

            if (activity.ParentSpanId != default)
            {
                writer.WritePropertyName("parentSpanId");
                writer.WriteStringValue(activity.ParentSpanId.ToHexString());
            }

            if (!string.IsNullOrEmpty(activity.TraceStateString))
            {
                writer.WritePropertyName("traceState");
                writer.WriteStringValue(activity.TraceStateString);
            }
        }

        private static void WriteSpanTiming(
            Utf8JsonWriter writer,
            Activity activity,
            long startUnixNano,
            long endUnixNano)
        {
            writer.WritePropertyName("name");
            writer.WriteStringValue(activity.DisplayName);
            writer.WritePropertyName("kind");
            writer.WriteNumberValue(MapKind(activity.Kind));
            writer.WritePropertyName("startTimeUnixNano");
            writer.WriteStringValue(startUnixNano.ToString(CultureInfo.InvariantCulture));
            writer.WritePropertyName("endTimeUnixNano");
            writer.WriteStringValue(endUnixNano.ToString(CultureInfo.InvariantCulture));
        }

        private static void WriteSpanAttributes(Utf8JsonWriter writer, Activity activity)
        {
            writer.WritePropertyName("attributes");
            writer.WriteStartArray();
            foreach (var tag in activity.TagObjects)
            {
                WriteAttribute(writer, tag.Key, tag.Value);
            }

            writer.WriteEndArray();
        }

        private static void WriteSpanEvents(Utf8JsonWriter writer, Activity activity)
        {
            writer.WritePropertyName("events");
            writer.WriteStartArray();
            foreach (var activityEvent in activity.Events)
            {
                writer.WriteStartObject();
                writer.WritePropertyName("timeUnixNano");
                writer.WriteStringValue(ToUnixTimeNanoseconds(activityEvent.Timestamp.UtcDateTime)
                    .ToString(CultureInfo.InvariantCulture));
                writer.WritePropertyName("name");
                writer.WriteStringValue(activityEvent.Name);
                writer.WritePropertyName("attributes");
                writer.WriteStartArray();
                foreach (var tag in activityEvent.Tags)
                {
                    WriteAttribute(writer, tag.Key, tag.Value);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        private static void WriteSpanLinks(Utf8JsonWriter writer, Activity activity)
        {
            writer.WritePropertyName("links");
            writer.WriteStartArray();
            foreach (var activityLink in activity.Links)
            {
                writer.WriteStartObject();
                writer.WritePropertyName("traceId");
                writer.WriteStringValue(activityLink.Context.TraceId.ToHexString());
                writer.WritePropertyName("spanId");
                writer.WriteStringValue(activityLink.Context.SpanId.ToHexString());
                writer.WritePropertyName("flags");
                writer.WriteNumberValue((uint)activityLink.Context.TraceFlags);
                if (!string.IsNullOrEmpty(activityLink.Context.TraceState))
                {
                    writer.WritePropertyName("traceState");
                    writer.WriteStringValue(activityLink.Context.TraceState);
                }

                writer.WritePropertyName("attributes");
                writer.WriteStartArray();
                foreach (var tag in activityLink.Tags)
                {
                    WriteAttribute(writer, tag.Key, tag.Value);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        private static void WriteSpanStatus(Utf8JsonWriter writer, Activity activity)
        {
            var status = activity.GetStatus();
            writer.WritePropertyName("status");
            writer.WriteStartObject();
            writer.WritePropertyName("code");
            writer.WriteNumberValue(MapStatusCode(status.StatusCode));
            writer.WritePropertyName("message");
            writer.WriteStringValue(TelemetryRedactor.RedactText(status.Description ?? string.Empty));
            writer.WriteEndObject();
        }

        private static void WriteAttribute(Utf8JsonWriter writer, string key, object value)
        {
            if (TelemetryRedactor.IsSensitiveKey(key))
            {
                return;
            }

            if (!OtlpUrlAttributeSanitizer.TrySanitize(key, value, out var sanitizedValue))
            {
                return;
            }

            if (sanitizedValue is string stringValue)
            {
                sanitizedValue = TelemetryRedactor.RedactText(stringValue);
            }

            writer.WriteStartObject();
            writer.WritePropertyName("key");
            writer.WriteStringValue(key);
            writer.WritePropertyName("value");
            OtlpJsonValueConverter.WriteAnyValue(writer, sanitizedValue);
            writer.WriteEndObject();
        }

        private void WriteStringAttribute(Utf8JsonWriter writer, string key, string value)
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

    }
}
