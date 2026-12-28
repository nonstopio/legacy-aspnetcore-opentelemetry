namespace Legacy.OpenTelemetry.Exporter.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Text;
    using System.Net;
    using System.Net.Http;
    using System.Linq;
    using System.Text.Json;
    using System.Reflection;
    using System.Collections.Concurrent;
    using System.Threading.Tasks;
    using Microsoft.Extensions.Configuration;
    using global::OpenTelemetry;
    using global::OpenTelemetry.Trace;
    using Legacy.OpenTelemetry.Tests.Infrastructure;
    using Xunit;

    public sealed class OtlpHttpTraceExporterTests
    {
        [Fact]
        public void RetryDelay_IsThreadSafeAndPreservesJitterRange()
        {
            using (var exporter = CreateExporter())
            {
                var getRetryDelay = typeof(OtlpHttpTraceExporter).GetMethod(
                    "GetRetryDelay",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var delays = new ConcurrentBag<TimeSpan>();
                var exceptions = new ConcurrentBag<Exception>();

                Parallel.For(0, 5000, i =>
                {
                    try
                    {
                        delays.Add((TimeSpan)getRetryDelay.Invoke(exporter, new object[] { (i % 3) + 1 }));
                    }
                    catch (Exception exception)
                    {
                        exceptions.Add(exception);
                    }
                });

                Assert.Empty(exceptions);
                Assert.Equal(5000, delays.Count);
                foreach (var delay in delays)
                {
                    Assert.True(
                        delay.TotalMilliseconds >= 400 && delay.TotalMilliseconds <= 599 ||
                        delay.TotalMilliseconds >= 800 && delay.TotalMilliseconds <= 999 ||
                        delay.TotalMilliseconds >= 1600 && delay.TotalMilliseconds <= 1799);
                }
            }
        }

        [Fact]
        public void BuildPayload_RemovesSensitiveQueryData()
        {
            using (var exporter = CreateExporter())
            using (var activity = new Activity("test-operation"))
            {
                activity.SetIdFormat(ActivityIdFormat.W3C);
                activity.Start();
                activity.SetTag("http.url", "https://example.test/orders?token=top-secret&user=42");
                activity.SetTag("url.query", "token=top-secret&user=42");
                activity.SetTag("custom.attribute", "preserved-value");
                activity.SetTag("authorization", "Bearer attribute-secret");
                activity.SetTag("custom.message", "token=message-secret");
                activity.Stop();

                var payload = Encoding.UTF8.GetString(exporter.BuildPayload(new List<Activity> { activity }));

                Assert.Contains("https://example.test/orders", payload);
                Assert.Contains("preserved-value", payload);
                Assert.DoesNotContain("top-secret", payload);
                Assert.DoesNotContain("attribute-secret", payload);
                Assert.DoesNotContain("message-secret", payload);
                Assert.Contains("[REDACTED]", payload);
                Assert.DoesNotContain("token=top-secret", payload);
                Assert.DoesNotContain("url.query", payload);
            }
        }

        [Fact]
        public void BuildPayload_IncludesActivityStructure()
        {
            using (var exporter = CreateExporter())
            using (var parent = new Activity("parent"))
            using (var source = new ActivitySource("Legacy.OpenTelemetry.Tests"))
            using (var listener = ListenTo(source))
            {
                parent.SetIdFormat(ActivityIdFormat.W3C);
                parent.Start();
                var linkContext = new ActivityContext(
                    ActivityTraceId.CreateRandom(),
                    ActivitySpanId.CreateRandom(),
                    ActivityTraceFlags.Recorded,
                    "link-vendor=value");
                var links = new[]
                {
                    new ActivityLink(linkContext, new ActivityTagsCollection { { "link.attribute", "link-value" } })
                };
                using (var activity = source.StartActivity(
                    "operation",
                    ActivityKind.Server,
                    parent.Context,
                    new ActivityTagsCollection { { "number", 42 } },
                    links))
                {
                    activity.TraceStateString = "vendor=value";
                    activity.AddEvent(new ActivityEvent("event-name", tags: new ActivityTagsCollection
                    {
                        { "event.attribute", "event-value" }
                    }));
                    activity.SetStatus(Status.Error.WithDescription("failed"));
                    activity.Stop();

                    var payload = Encoding.UTF8.GetString(exporter.BuildPayload(new List<Activity> { activity }));
                    using (var document = JsonDocument.Parse(payload))
                    {
                        var resourceSpan = Assert.Single(document.RootElement.GetProperty("resourceSpans").EnumerateArray());
                        var resource = ReadAttributes(resourceSpan.GetProperty("resource").GetProperty("attributes"));
                        Assert.Equal("test-service", resource["service.name"].GetProperty("stringValue").GetString());
                        Assert.Equal("test", resource["deployment.environment"].GetProperty("stringValue").GetString());
                        Assert.False(string.IsNullOrWhiteSpace(resource["service.version"].GetProperty("stringValue").GetString()));
                        Assert.False(string.IsNullOrWhiteSpace(resource["host.name"].GetProperty("stringValue").GetString()));
                        Assert.False(string.IsNullOrWhiteSpace(resource["host.id"].GetProperty("stringValue").GetString()));

                        var scope = Assert.Single(resourceSpan.GetProperty("scopeSpans").EnumerateArray());
                        var span = Assert.Single(scope.GetProperty("spans").EnumerateArray());
                        Assert.Equal(activity.TraceId.ToHexString(), span.GetProperty("traceId").GetString());
                        Assert.Equal(activity.SpanId.ToHexString(), span.GetProperty("spanId").GetString());
                        Assert.Equal(activity.ParentSpanId.ToHexString(), span.GetProperty("parentSpanId").GetString());
                        Assert.Equal(1U, span.GetProperty("flags").GetUInt32());
                        Assert.Equal("vendor=value", span.GetProperty("traceState").GetString());
                        Assert.Equal("operation", span.GetProperty("name").GetString());
                        Assert.Equal(2, span.GetProperty("kind").GetInt32());
                        Assert.True(long.Parse(span.GetProperty("endTimeUnixNano").GetString()) >=
                            long.Parse(span.GetProperty("startTimeUnixNano").GetString()));
                        Assert.Equal("42", ReadAttributes(span.GetProperty("attributes"))["number"].GetProperty("intValue").GetString());

                        var activityEvent = Assert.Single(span.GetProperty("events").EnumerateArray());
                        Assert.Equal("event-name", activityEvent.GetProperty("name").GetString());
                        Assert.Equal("event-value", ReadAttributes(activityEvent.GetProperty("attributes"))["event.attribute"].GetProperty("stringValue").GetString());

                        var link = Assert.Single(span.GetProperty("links").EnumerateArray());
                        Assert.Equal(linkContext.TraceId.ToHexString(), link.GetProperty("traceId").GetString());
                        Assert.Equal(linkContext.SpanId.ToHexString(), link.GetProperty("spanId").GetString());
                        Assert.Equal(1U, link.GetProperty("flags").GetUInt32());
                        Assert.Equal("link-vendor=value", link.GetProperty("traceState").GetString());
                        Assert.Equal("link-value", ReadAttributes(link.GetProperty("attributes"))["link.attribute"].GetProperty("stringValue").GetString());
                        Assert.Equal(2, span.GetProperty("status").GetProperty("code").GetInt32());
                        Assert.Equal("failed", span.GetProperty("status").GetProperty("message").GetString());
                    }
                }

                parent.Stop();
            }
        }

        [Fact]
        public void BuildPayload_PreservesSubMillisecondSpanPrecision()
        {
            using (var exporter = CreateExporter())
            using (var activity = new Activity("operation"))
            {
                var start = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1234);
                var end = start.AddTicks(4000);
                activity.SetIdFormat(ActivityIdFormat.W3C);
                activity.Start();
                activity.SetStartTime(start);
                activity.SetEndTime(end);

                using (var document = JsonDocument.Parse(exporter.BuildPayload(new[] { activity })))
                {
                    var span = ReadSingleSpan(document);
                    var startUnixNano = long.Parse(span.GetProperty("startTimeUnixNano").GetString());
                    var endUnixNano = long.Parse(span.GetProperty("endTimeUnixNano").GetString());

                    Assert.Equal(400000L, endUnixNano - startUnixNano);
                }
            }
        }

        [Theory]
        [InlineData(ActivityKind.Internal, 1)]
        [InlineData(ActivityKind.Server, 2)]
        [InlineData(ActivityKind.Client, 3)]
        [InlineData(ActivityKind.Producer, 4)]
        [InlineData(ActivityKind.Consumer, 5)]
        public void BuildPayload_MapsEveryActivityKind(ActivityKind kind, int expected)
        {
            using (var exporter = CreateExporter())
            using (var source = new ActivitySource("Legacy.OpenTelemetry.KindTests"))
            using (var listener = ListenTo(source))
            using (var activity = source.StartActivity("operation", kind))
            {
                activity.Stop();
                using (var document = JsonDocument.Parse(exporter.BuildPayload(new[] { activity })))
                {
                    Assert.Equal(expected, ReadSingleSpan(document).GetProperty("kind").GetInt32());
                }
            }
        }

        [Fact]
        public void BuildPayload_MapsOkStatusAndOmitsAbsentOptionalFields()
        {
            using (var exporter = CreateExporter())
            using (var activity = CreateStoppedActivity(Status.Ok))
            using (var document = JsonDocument.Parse(exporter.BuildPayload(new[] { activity })))
            {
                var span = ReadSingleSpan(document);
                Assert.Equal(1, span.GetProperty("status").GetProperty("code").GetInt32());
                Assert.Equal(string.Empty, span.GetProperty("status").GetProperty("message").GetString());
                Assert.False(span.TryGetProperty("parentSpanId", out _));
                Assert.False(span.TryGetProperty("traceState", out _));
                Assert.Empty(span.GetProperty("events").EnumerateArray());
                Assert.Empty(span.GetProperty("links").EnumerateArray());
            }
        }

        [Fact]
        public void Export_EmptyBatchSucceedsWithoutHttpRequest()
        {
            var handler = new RecordingHandler();
            using (var client = new HttpClient(handler))
            using (var exporter = CreateExporter(new SingleClientFactory(client), 0))
            {
                var result = exporter.ExportActivities(Array.Empty<Activity>());

                Assert.Equal(ExportResult.Success, result);
                Assert.Equal(0, handler.CallCount);
            }
        }

        [Fact]
        public void Export_ProcessesBatchOfActivities()
        {
            var handler = new RecordingHandler();
            handler.Enqueue(HttpStatusCode.OK);
            using (var client = new HttpClient(handler))
            using (var exporter = CreateExporter(new SingleClientFactory(client), 0))
            using (var activity = CreateStoppedActivity())
            {
                var batch = CreateBatch(activity);
                var result = exporter.Export(in batch);

                Assert.Equal(ExportResult.Success, result);
                Assert.Equal(1, handler.CallCount);
            }
        }

        [Fact]
        public void Export_ReturnsFailureWhenBatchEnumerationThrows()
        {
            using (var exporter = CreateExporter())
            {
                Assert.Equal(
                    ExportResult.Failure,
                    exporter.ExportBatch(_ => throw new InvalidOperationException("batch failure")));
            }
        }

        [Fact]
        public void Export_ReturnsFailureForInvalidBatch()
        {
            using (var exporter = CreateExporter())
            {
                var batch = default(Batch<Activity>);

                Assert.Equal(ExportResult.Failure, exporter.Export(in batch));
            }
        }

        [Fact]
        public void ExportActivities_ReturnsFailureForNullActivities()
        {
            using (var exporter = CreateExporter())
            {
                Assert.Equal(ExportResult.Failure, exporter.ExportActivities(null));
            }
        }

        [Fact]
        public void Export_SendsJsonToTraceEndpoint()
        {
            var handler = new RecordingHandler();
            handler.Enqueue(HttpStatusCode.OK);
            using (var client = new HttpClient(handler))
            using (var exporter = CreateExporter(new SingleClientFactory(client), 0))
            using (var activity = CreateStoppedActivity())
            {
                var result = exporter.ExportActivities(new[] { activity });

                Assert.Equal(ExportResult.Success, result);
                Assert.Equal("https://collector.example/v1/traces", handler.RequestUri.AbsoluteUri);
                Assert.Equal("application/json", handler.ContentType);
                Assert.Contains("resourceSpans", handler.Body);
            }
        }

        [Fact]
        public void Export_DoesNotRetryBadRequest()
        {
            var handler = new RecordingHandler();
            handler.Enqueue(HttpStatusCode.BadRequest);
            using (var client = new HttpClient(handler))
            using (var exporter = CreateExporter(new SingleClientFactory(client), 1))
            using (var activity = CreateStoppedActivity())
            {
                Assert.Equal(ExportResult.Failure, exporter.ExportActivities(new[] { activity }));
                Assert.Equal(1, handler.CallCount);
            }
        }

        [Fact]
        public void Export_RetriesServerFailure()
        {
            var handler = new RecordingHandler();
            handler.Enqueue(HttpStatusCode.InternalServerError);
            handler.Enqueue(HttpStatusCode.OK);
            using (var client = new HttpClient(handler))
            using (var exporter = CreateExporter(new SingleClientFactory(client), 1))
            using (var activity = CreateStoppedActivity())
            {
                Assert.Equal(ExportResult.Success, exporter.ExportActivities(new[] { activity }));
                Assert.Equal(2, handler.CallCount);
            }
        }

        [Theory]
        [InlineData(HttpStatusCode.RequestTimeout)]
        [InlineData((HttpStatusCode)429)]
        public void Export_DoesNotRetryRequestTimeoutOrRateLimitWhenRetriesAreDisabled(HttpStatusCode statusCode)
        {
            var handler = new RecordingHandler();
            handler.Enqueue(statusCode);
            using (var client = new HttpClient(handler))
            using (var exporter = CreateExporter(new SingleClientFactory(client), 0))
            using (var activity = CreateStoppedActivity())
            {
                Assert.Equal(ExportResult.Failure, exporter.ExportActivities(new[] { activity }));
                Assert.Equal(1, handler.CallCount);
            }
        }

        [Fact]
        public void Export_RetriesTransportFailureWithoutResponse()
        {
            var handler = new RecordingHandler();
            handler.EnqueueException(new HttpRequestException("transport failure"));
            handler.Enqueue(HttpStatusCode.OK);
            using (var client = new HttpClient(handler))
            using (var exporter = CreateExporter(new SingleClientFactory(client), 1))
            using (var activity = CreateStoppedActivity())
            {
                Assert.Equal(ExportResult.Success, exporter.ExportActivities(new[] { activity }));
                Assert.Equal(2, handler.CallCount);
            }
        }

        [Fact]
        public async Task Export_UsesOwnedHttpClientWhenNoFactoryIsConfigured()
        {
            using (var server = new LoopbackHttpServer())
            using (var exporter = new OtlpHttpTraceExporter(
                server.BaseAddress,
                "service",
                "test",
                CreateConfiguration(0)))
            using (var activity = CreateStoppedActivity())
            {
                var receive = server.ReceiveAndRespondAsync();
                Assert.Equal(ExportResult.Success, exporter.ExportActivities(new[] { activity }));
                Assert.Equal("POST", (await receive).Method);
            }
        }

        [Fact]
        public async Task Export_DeliversOverLoopbackHttp()
        {
            using (var server = new LoopbackHttpServer())
            using (var client = new HttpClient())
            using (var exporter = CreateExporter(new SingleClientFactory(client), 0, server.BaseAddress))
            using (var activity = CreateStoppedActivity())
            {
                var receive = server.ReceiveAndRespondAsync();
                var result = exporter.ExportActivities(new[] { activity });
                var request = await receive;

                Assert.Equal(ExportResult.Success, result);
                Assert.Equal("POST", request.Method);
                Assert.Equal("/v1/traces", request.Path);
                Assert.Equal("application/json", request.Headers["Content-Type"]);
                Assert.Contains("resourceSpans", request.Body);
            }
        }

        [Fact]
        public void Constructor_RejectsNullFactory()
        {
            Assert.Throws<ArgumentNullException>(() => new OtlpHttpTraceExporter(
                new Uri("https://collector.example"),
                "service",
                "test",
                (IHttpClientFactory)null,
                CreateConfiguration(0)));
        }

        [Fact]
        public void Constructor_AllowsMissingOtlpSettings()
        {
            using (var client = new HttpClient(new RecordingHandler()))
            using (var exporter = new OtlpHttpTraceExporter(
                new Uri("https://collector.example"),
                "service",
                "test",
                new SingleClientFactory(client),
                new ObservabilitySettings { Otlp = null }))
            {
                Assert.NotNull(exporter);
            }
        }

        private static OtlpHttpTraceExporter CreateExporter()
        {
            var configuration = new ConfigurationBuilder().Build();
            return new OtlpHttpTraceExporter(
                new Uri("https://collector.example/"),
                "test-service",
                "test",
                configuration);
        }

        private static Batch<Activity> CreateBatch(Activity activity)
        {
            return (Batch<Activity>)Activator.CreateInstance(
                typeof(Batch<Activity>),
                BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null,
                args: new object[] { activity },
                culture: null);
        }

        private static OtlpHttpTraceExporter CreateExporter(
            IHttpClientFactory factory,
            int retries,
            Uri endpoint = null)
        {
            return new OtlpHttpTraceExporter(
                endpoint ?? new Uri("https://collector.example/"),
                "test-service",
                "test",
                factory,
                CreateConfiguration(retries));
        }

        private static IConfiguration CreateConfiguration(int retries)
        {
            return new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["Observability:TracingExporter:MaxRetryCount"] = retries.ToString(),
                ["Observability:TracingExporter:HttpExportOperationTimeoutMilliseconds"] = "5000"
            }).Build();
        }

        private static Activity CreateStoppedActivity(Status? status = null)
        {
            var activity = new Activity("operation");
            activity.SetIdFormat(ActivityIdFormat.W3C);
            activity.Start();
            if (status.HasValue)
            {
                activity.SetStatus(status.Value);
            }

            activity.Stop();
            return activity;
        }

        private static ActivityListener ListenTo(ActivitySource source)
        {
            var listener = new ActivityListener
            {
                ShouldListenTo = candidate => candidate == source,
                Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllDataAndRecorded
            };
            ActivitySource.AddActivityListener(listener);
            return listener;
        }

        private static Dictionary<string, JsonElement> ReadAttributes(JsonElement attributes) =>
            attributes.EnumerateArray().ToDictionary(
                attribute => attribute.GetProperty("key").GetString(),
                attribute => attribute.GetProperty("value"));

        private static JsonElement ReadSingleSpan(JsonDocument document) =>
            document.RootElement.GetProperty("resourceSpans")[0]
                .GetProperty("scopeSpans")[0]
                .GetProperty("spans")[0];
    }
}
