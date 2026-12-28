namespace Legacy.OpenTelemetry.Serilog.Tests
{
    using global::Serilog.Events;
    using global::Serilog.Parsing;
    using Legacy.OpenTelemetry.Tests.Infrastructure;
    using Microsoft.Extensions.Configuration;
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Reflection;
    using System.Text;
    using System.Text.Json;
    using System.Threading.Tasks;
    using Xunit;

    public sealed class OtlpHttpLogSinkTests
    {
        [Fact]
        public void RetryDelay_IsThreadSafeAndPreservesJitterRange()
        {
            using (var client = new HttpClient(new RecordingHandler()))
            using (var sink = CreateSink(client, 0))
            {
                var getRetryDelay = typeof(OtlpHttpLogSink).GetMethod(
                    "GetRetryDelay",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var delays = new ConcurrentBag<TimeSpan>();
                var exceptions = new ConcurrentBag<Exception>();

                Parallel.For(0, 5000, i =>
                {
                    try
                    {
                        delays.Add((TimeSpan)getRetryDelay.Invoke(sink, new object[] { (i % 3) + 1 }));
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
        public void Constructor_RejectsNullHttpDependencies()
        {
            Assert.Throws<ArgumentNullException>(() => new OtlpHttpLogSink(
                new Uri("https://collector.example"), "service", "test", (HttpClient)null, CreateConfiguration(0)));
            Assert.Throws<ArgumentNullException>(() => new OtlpHttpLogSink(
                new Uri("https://collector.example"), "service", "test", (IHttpClientFactory)null, CreateConfiguration(0)));
        }

        [Fact]
        public void Constructors_SupportConfigurationAndSettingsOverloads()
        {
            using (var emptyConfigurationSink = new OtlpHttpLogSink(
                new Uri("https://collector.example"),
                "service",
                "test",
                new ConfigurationBuilder().Build()))
            using (var configuredSink = new OtlpHttpLogSink(
                new Uri("https://collector.example"),
                "service",
                "test",
                CreateConfiguration(0)))
            using (var settingsSink = new OtlpHttpLogSink(
                new Uri("https://collector.example"),
                "service",
                "test",
                new ObservabilitySettings()))
            using (var client = new HttpClient(new RecordingHandler()))
            using (var factorySink = new OtlpHttpLogSink(
                new Uri("https://collector.example"),
                "service",
                "test",
                new SingleClientFactory(client),
                new ObservabilitySettings()))
            using (var nullOtlpSink = new OtlpHttpLogSink(
                new Uri("https://collector.example"),
                "service",
                "test",
                new SingleClientFactory(new HttpClient(new RecordingHandler())),
                new ObservabilitySettings { Otlp = null }))
            {
                Assert.NotNull(emptyConfigurationSink);
                Assert.NotNull(configuredSink);
                Assert.NotNull(settingsSink);
                Assert.NotNull(factorySink);
                Assert.NotNull(nullOtlpSink);
            }
        }

        [Fact]
        public void BuildPayload_MapsLogRecordAndPropertyValues()
        {
            using (var client = new HttpClient(new RecordingHandler()))
            using (var sink = CreateSink(client, 0))
            {
                var logEvent = CreateLogEvent(LogEventLevel.Warning, new InvalidOperationException("failure"),
                    new LogEventProperty("TraceId", new ScalarValue("trace-value")),
                    new LogEventProperty("SpanId", new ScalarValue("span-value")),
                    new LogEventProperty("ApiKey", new ScalarValue("property-secret")),
                    new LogEventProperty("Count", new ScalarValue(42)),
                    new LogEventProperty("Enabled", new ScalarValue(true)),
                    new LogEventProperty("Items", new SequenceValue(new LogEventPropertyValue[]
                    {
                        new ScalarValue("one"), new ScalarValue(2)
                    })),
                    new LogEventProperty("Object", new StructureValue(new[]
                    {
                        new LogEventProperty("Name", new ScalarValue("value")),
                        new LogEventProperty("Password", new ScalarValue("nested-secret"))
                    })));

                var payload = Encoding.UTF8.GetString(sink.BuildPayload(new[] { logEvent }));
                using (var document = JsonDocument.Parse(payload))
                {
                    var resourceLog = Assert.Single(document.RootElement.GetProperty("resourceLogs").EnumerateArray());
                    var resource = ReadAttributes(resourceLog.GetProperty("resource").GetProperty("attributes"));
                    Assert.Equal("test-service", resource["service.name"].GetProperty("stringValue").GetString());
                    Assert.Equal("test", resource["deployment.environment"].GetProperty("stringValue").GetString());
                    Assert.False(string.IsNullOrWhiteSpace(resource["service.version"].GetProperty("stringValue").GetString()));
                    Assert.False(string.IsNullOrWhiteSpace(resource["host.name"].GetProperty("stringValue").GetString()));
                    Assert.False(string.IsNullOrWhiteSpace(resource["host.id"].GetProperty("stringValue").GetString()));

                    var scope = Assert.Single(resourceLog.GetProperty("scopeLogs").EnumerateArray());
                    var record = Assert.Single(scope.GetProperty("logRecords").EnumerateArray());
                    Assert.True(long.Parse(record.GetProperty("timeUnixNano").GetString()) > 0);
                    Assert.Equal("trace-value", record.GetProperty("traceId").GetString());
                    Assert.Equal("span-value", record.GetProperty("spanId").GetString());
                    Assert.Equal(13, record.GetProperty("severityNumber").GetInt32());
                    Assert.Equal("Warning", record.GetProperty("severityText").GetString());
                    Assert.Contains("hello", record.GetProperty("body").GetProperty("stringValue").GetString());
                    Assert.Contains("world", record.GetProperty("body").GetProperty("stringValue").GetString());

                    var attributes = ReadAttributes(record.GetProperty("attributes"));
                    Assert.Equal("42", attributes["Count"].GetProperty("intValue").GetString());
                    Assert.Equal("[REDACTED]", attributes["ApiKey"].GetProperty("stringValue").GetString());
                    Assert.DoesNotContain("property-secret", payload);
                    Assert.True(attributes["Enabled"].GetProperty("boolValue").GetBoolean());
                    Assert.Equal(2, attributes["Items"].GetProperty("arrayValue").GetProperty("values").GetArrayLength());
                    Assert.Equal("value", attributes["Object"].GetProperty("kvlistValue").GetProperty("values")[0]
                        .GetProperty("value").GetProperty("stringValue").GetString());
                    Assert.Equal("[REDACTED]", attributes["Object"].GetProperty("kvlistValue").GetProperty("values")[1]
                        .GetProperty("value").GetProperty("stringValue").GetString());
                    Assert.DoesNotContain("nested-secret", payload);
                    Assert.Equal("failure", attributes["exception.message"].GetProperty("stringValue").GetString());
                    Assert.Contains("InvalidOperationException", attributes["exception.stacktrace"].GetProperty("stringValue").GetString());
                }
            }
        }

        [Fact]
        public void BuildPayload_PreservesSubMillisecondLogTimestampPrecision()
        {
            var timestamp = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero).AddTicks(4000);
            using (var client = new HttpClient(new RecordingHandler()))
            using (var sink = CreateSink(client, 0))
            {
                var logEvent = new LogEvent(
                    timestamp,
                    LogEventLevel.Information,
                    null,
                    new MessageTemplateParser().Parse("hello"),
                    Enumerable.Empty<LogEventProperty>());

                using (var document = JsonDocument.Parse(sink.BuildPayload(new[] { logEvent })))
                {
                    var record = ReadSingleRecord(document);
                    var expected = (timestamp.UtcDateTime.Ticks -
                        new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks) * 100L;

                    Assert.Equal(expected, long.Parse(record.GetProperty("timeUnixNano").GetString()));
                }
            }
        }

        [Theory]
        [InlineData(LogEventLevel.Verbose, 1)]
        [InlineData(LogEventLevel.Debug, 5)]
        [InlineData(LogEventLevel.Information, 9)]
        [InlineData(LogEventLevel.Warning, 13)]
        [InlineData(LogEventLevel.Error, 17)]
        [InlineData(LogEventLevel.Fatal, 21)]
        public void BuildPayload_MapsEverySeverity(LogEventLevel level, int expected)
        {
            using (var client = new HttpClient(new RecordingHandler()))
            using (var sink = CreateSink(client, 0))
            using (var document = JsonDocument.Parse(sink.BuildPayload(new[] { CreateLogEvent(level) })))
            {
                Assert.Equal(expected, ReadSingleRecord(document).GetProperty("severityNumber").GetInt32());
            }
        }

        [Fact]
        public void BuildPayload_PreservesAllScalarAndDictionaryShapes()
        {
            var dictionary = new DictionaryValue(new[]
            {
                new KeyValuePair<ScalarValue, LogEventPropertyValue>(new ScalarValue(7), new ScalarValue("seven")),
                new KeyValuePair<ScalarValue, LogEventPropertyValue>(new ScalarValue(null), new ScalarValue("empty-key")),
                new KeyValuePair<ScalarValue, LogEventPropertyValue>(new ScalarValue("ApiKey"), new ScalarValue("dictionary-secret"))
            });
            var dateTime = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            var dateTimeOffset = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(5.5));
            using (var client = new HttpClient(new RecordingHandler()))
            using (var sink = CreateSink(client, 0))
            using (var document = JsonDocument.Parse(sink.BuildPayload(new[]
            {
                CreateLogEvent(properties: new[]
                {
                    new LogEventProperty("Null", new ScalarValue(null)),
                    new LogEventProperty("Byte", new ScalarValue((byte)1)),
                    new LogEventProperty("SByte", new ScalarValue((sbyte)-2)),
                    new LogEventProperty("Short", new ScalarValue((short)-3)),
                    new LogEventProperty("UShort", new ScalarValue((ushort)4)),
                    new LogEventProperty("Int", new ScalarValue(-5)),
                    new LogEventProperty("UInt", new ScalarValue((uint)6)),
                    new LogEventProperty("Signed", new ScalarValue(long.MinValue)),
                    new LogEventProperty("UnsignedInt", new ScalarValue((ulong)long.MaxValue)),
                    new LogEventProperty("Unsigned", new ScalarValue(ulong.MaxValue)),
                    new LogEventProperty("Float", new ScalarValue(0.5f)),
                    new LogEventProperty("Decimal", new ScalarValue(1.25m)),
                    new LogEventProperty("NaN", new ScalarValue(double.NaN)),
                    new LogEventProperty("PositiveInfinity", new ScalarValue(double.PositiveInfinity)),
                    new LogEventProperty("NegativeInfinity", new ScalarValue(double.NegativeInfinity)),
                    new LogEventProperty("Date", new ScalarValue(dateTime)),
                    new LogEventProperty("Offset", new ScalarValue(dateTimeOffset)),
                    new LogEventProperty("Escaped", new ScalarValue("quote \" slash \\ newline\n नमस्ते")),
                    new LogEventProperty("Dictionary", dictionary)
                })
            })))
            {
                var record = ReadSingleRecord(document);
                Assert.False(record.TryGetProperty("traceId", out _));
                Assert.False(record.TryGetProperty("spanId", out _));
                var attributes = ReadAttributes(record.GetProperty("attributes"));
                Assert.Equal(JsonValueKind.Object, attributes["Null"].ValueKind);
                Assert.Empty(attributes["Null"].EnumerateObject());
                Assert.Equal("1", attributes["Byte"].GetProperty("intValue").GetString());
                Assert.Equal("-2", attributes["SByte"].GetProperty("intValue").GetString());
                Assert.Equal("-3", attributes["Short"].GetProperty("intValue").GetString());
                Assert.Equal("4", attributes["UShort"].GetProperty("intValue").GetString());
                Assert.Equal("-5", attributes["Int"].GetProperty("intValue").GetString());
                Assert.Equal("6", attributes["UInt"].GetProperty("intValue").GetString());
                Assert.Equal(long.MinValue.ToString(CultureInfo.InvariantCulture), attributes["Signed"].GetProperty("intValue").GetString());
                Assert.Equal(long.MaxValue.ToString(CultureInfo.InvariantCulture), attributes["UnsignedInt"].GetProperty("intValue").GetString());
                Assert.Equal(ulong.MaxValue.ToString(CultureInfo.InvariantCulture), attributes["Unsigned"].GetProperty("stringValue").GetString());
                Assert.Equal(0.5, attributes["Float"].GetProperty("doubleValue").GetDouble());
                Assert.Equal(1.25, attributes["Decimal"].GetProperty("doubleValue").GetDouble());
                Assert.Equal("NaN", attributes["NaN"].GetProperty("doubleValue").GetString());
                Assert.Equal("Infinity", attributes["PositiveInfinity"].GetProperty("doubleValue").GetString());
                Assert.Equal("-Infinity", attributes["NegativeInfinity"].GetProperty("doubleValue").GetString());
                Assert.Equal(dateTime.ToString("O"), attributes["Date"].GetProperty("stringValue").GetString());
                Assert.Equal(dateTimeOffset.ToString("O"), attributes["Offset"].GetProperty("stringValue").GetString());
                Assert.Equal("quote \" slash \\ newline\n नमस्ते", attributes["Escaped"].GetProperty("stringValue").GetString());
                var entry = attributes["Dictionary"].GetProperty("kvlistValue").GetProperty("values")[0];
                Assert.Equal("7", entry.GetProperty("key").GetString());
                Assert.Equal("seven", entry.GetProperty("value").GetProperty("stringValue").GetString());
                Assert.Equal(string.Empty, attributes["Dictionary"].GetProperty("kvlistValue").GetProperty("values")[1]
                    .GetProperty("key").GetString());
                Assert.Equal("[REDACTED]", attributes["Dictionary"].GetProperty("kvlistValue").GetProperty("values")[2]
                    .GetProperty("value").GetProperty("stringValue").GetString());
            }
        }

        [Fact]
        public async Task EmitBatchAsync_EmptyBatchDoesNothing()
        {
            var handler = new RecordingHandler();
            using (var client = new HttpClient(handler))
            using (var sink = CreateSink(client, 0))
            {
                await sink.EmitBatchAsync(Array.Empty<LogEvent>());

                Assert.Equal(0, handler.CallCount);
                Assert.Equal(0, sink.SentEventCount);
                Assert.Equal(0, sink.DroppedEventCount);
                await sink.OnEmptyBatchAsync();
            }
        }

        [Fact]
        public async Task EmitBatchAsync_EnumeratesNonListBatch()
        {
            var handler = new RecordingHandler();
            using (var client = new HttpClient(handler))
            using (var sink = CreateSink(client, 0))
            {
                await sink.EmitBatchAsync(Enumerate(CreateLogEvent()));

                Assert.Equal(1, handler.CallCount);
            }
        }

        [Fact]
        public async Task EmitBatchAsync_SuccessSendsJsonAndUpdatesCounter()
        {
            var handler = new RecordingHandler();
            handler.Enqueue(HttpStatusCode.OK);
            using (var client = new HttpClient(handler))
            using (var sink = CreateSink(client, 0))
            {
                await sink.EmitBatchAsync(new[] { CreateLogEvent() });

                Assert.Equal("https://collector.example/v1/logs", handler.RequestUri.AbsoluteUri);
                Assert.Equal("application/json", handler.ContentType);
                Assert.Contains("resourceLogs", handler.Body);
                Assert.Equal(1, sink.SentEventCount);
                Assert.Equal(0, sink.DroppedBatchCount);
            }
        }

        [Fact]
        public async Task EmitBatchAsync_AppliesHeadersToRequestWithoutMutatingInjectedClient()
        {
            using (var server = new LoopbackHttpServer())
            using (var client = new HttpClient())
            using (var sink = new OtlpHttpLogSink(
                server.BaseAddress,
                "service",
                "test",
                client,
                CreateConfiguration(0, "Authorization=Bearer secret,Content-Disposition=attachment")))
            {
                Assert.Null(client.DefaultRequestHeaders.Authorization);
                var receive = server.ReceiveAndRespondAsync();

                await sink.EmitBatchAsync(new[] { CreateLogEvent() });
                var request = await receive;

                Assert.Equal("Bearer secret", request.Headers["Authorization"]);
                Assert.Equal("attachment", request.Headers["Content-Disposition"]);
                Assert.Null(client.DefaultRequestHeaders.Authorization);
            }
        }

        [Fact]
        public async Task EmitBatchAsync_BadRequestIsDroppedWithoutRetry()
        {
            var handler = new RecordingHandler();
            handler.Enqueue(HttpStatusCode.BadRequest);
            using (var client = new HttpClient(handler))
            using (var sink = CreateSink(client, 1))
            {
                await sink.EmitBatchAsync(new[] { CreateLogEvent(), CreateLogEvent() });

                Assert.Equal(1, handler.CallCount);
                Assert.Equal(0, sink.SentEventCount);
                Assert.Equal(2, sink.DroppedEventCount);
                Assert.Equal(1, sink.DroppedBatchCount);
            }
        }

        [Theory]
        [InlineData(HttpStatusCode.RequestTimeout)]
        [InlineData((HttpStatusCode)429)]
        public async Task EmitBatchAsync_DropsRetryableStatusWhenRetriesAreDisabled(HttpStatusCode statusCode)
        {
            var handler = new RecordingHandler();
            handler.Enqueue(statusCode);
            using (var client = new HttpClient(handler))
            using (var sink = CreateSink(client, 0))
            {
                await sink.EmitBatchAsync(new[] { CreateLogEvent() });

                Assert.Equal(1, handler.CallCount);
                Assert.Equal(1, sink.DroppedBatchCount);
            }
        }

        [Fact]
        public async Task EmitBatchAsync_RetriesTransientFailure()
        {
            var handler = new RecordingHandler();
            handler.Enqueue(HttpStatusCode.InternalServerError);
            handler.Enqueue(HttpStatusCode.OK);
            using (var client = new HttpClient(handler))
            using (var sink = CreateSink(client, 1))
            {
                await sink.EmitBatchAsync(new[] { CreateLogEvent() });

                Assert.Equal(2, handler.CallCount);
                Assert.Equal(1, sink.SentEventCount);
            }
        }

        [Fact]
        public async Task EmitBatchAsync_RetriesTransportFailureWithoutResponse()
        {
            var handler = new RecordingHandler();
            handler.EnqueueException(new HttpRequestException("transport failure"));
            handler.Enqueue(HttpStatusCode.OK);
            using (var client = new HttpClient(handler))
            using (var sink = CreateSink(client, 1))
            {
                await sink.EmitBatchAsync(new[] { CreateLogEvent() });

                Assert.Equal(2, handler.CallCount);
                Assert.Equal(1, sink.SentEventCount);
            }
        }

        [Fact]
        public async Task EmitBatchAsync_DropsBatchWhenRequestThrows()
        {
            var handler = new RecordingHandler();
            handler.EnqueueException(new HttpRequestException("transport failure"));
            using (var client = new HttpClient(handler))
            using (var sink = CreateSink(client, 0))
            {
                await sink.EmitBatchAsync(new[] { CreateLogEvent() });

                Assert.Equal(1, sink.DroppedBatchCount);
                Assert.Equal(1, sink.DroppedEventCount);
            }
        }

        [Fact]
        public async Task EmitBatchAsync_DropsBatchWhenClientFactoryThrows()
        {
            using (var sink = new OtlpHttpLogSink(
                new Uri("https://collector.example"),
                "service",
                "test",
                new ThrowingClientFactory(),
                new ObservabilitySettings()))
            {
                await sink.EmitBatchAsync(new[] { CreateLogEvent() });

                Assert.Equal(1, sink.DroppedBatchCount);
                Assert.Equal(1, sink.DroppedEventCount);
            }
        }

        [Fact]
        public void BuildPayload_MapsUnknownSeverityToZero()
        {
            using (var client = new HttpClient(new RecordingHandler()))
            using (var sink = CreateSink(client, 0))
            using (var document = JsonDocument.Parse(sink.BuildPayload(new[]
            {
                CreateLogEvent((LogEventLevel)999)
            })))
            {
                Assert.Equal(0, ReadSingleRecord(document).GetProperty("severityNumber").GetInt32());
            }
        }

        [Fact]
        public void BuildPayload_OmitsNonStringCorrelationProperties()
        {
            using (var client = new HttpClient(new RecordingHandler()))
            using (var sink = CreateSink(client, 0))
            using (var document = JsonDocument.Parse(sink.BuildPayload(new[]
            {
                CreateLogEvent(properties: new[]
                {
                    new LogEventProperty("TraceId", new SequenceValue(new LogEventPropertyValue[]
                    {
                        new ScalarValue("not-a-correlation-id")
                    })),
                    new LogEventProperty("SpanId", new ScalarValue(43)),
                })
            })))
            {
                var record = ReadSingleRecord(document);
                Assert.False(record.TryGetProperty("traceId", out _));
                Assert.False(record.TryGetProperty("spanId", out _));
            }
        }

        [Fact]
        public void BuildPayload_RendersUnknownPropertyValue()
        {
            using (var client = new HttpClient(new RecordingHandler()))
            using (var sink = CreateSink(client, 0))
            using (var document = JsonDocument.Parse(sink.BuildPayload(new[]
            {
                CreateLogEvent(properties: new[]
                {
                    new LogEventProperty("Custom", new CustomPropertyValue())
                })
            })))
            {
                var attributes = ReadAttributes(ReadSingleRecord(document).GetProperty("attributes"));
                Assert.Equal("custom-value", attributes["Custom"].GetProperty("stringValue").GetString());
            }
        }

        [Fact]
        public async Task EmitBatchAsync_DeliversOverLoopbackHttp()
        {
            using (var server = new LoopbackHttpServer())
            using (var client = new HttpClient())
            using (var sink = new OtlpHttpLogSink(server.BaseAddress, "service", "test",
                new SingleClientFactory(client), CreateConfiguration(0)))
            {
                var receive = server.ReceiveAndRespondAsync();
                await sink.EmitBatchAsync(new[] { CreateLogEvent() });
                var request = await receive;

                Assert.Equal("POST", request.Method);
                Assert.Equal("/v1/logs", request.Path);
                Assert.Equal("application/json", request.Headers["Content-Type"]);
                Assert.Contains("resourceLogs", request.Body);
            }
        }

        private static OtlpHttpLogSink CreateSink(HttpClient client, int retries) =>
            new OtlpHttpLogSink(new Uri("https://collector.example/"), "test-service", "test", client,
                CreateConfiguration(retries));

        private static IConfiguration CreateConfiguration(int retries, string headers = null)
        {
            var values = new Dictionary<string, string>
            {
                ["Observability:LoggingExporter:MaxRetryCount"] = retries.ToString(),
                ["Observability:LoggingExporter:HttpExportOperationTimeoutMilliseconds"] = "5000"
            };
            if (headers != null)
            {
                values["Observability:Otlp:Headers"] = headers;
            }

            return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        }

        private static LogEvent CreateLogEvent(
            LogEventLevel level = LogEventLevel.Information,
            Exception exception = null,
            params LogEventProperty[] properties)
        {
            return new LogEvent(DateTimeOffset.UtcNow, level, exception,
                new MessageTemplateParser().Parse("hello {Name}"),
                WithName(properties));
        }

        private static IEnumerable<LogEventProperty> WithName(IEnumerable<LogEventProperty> properties)
        {
            yield return new LogEventProperty("Name", new ScalarValue("world"));
            foreach (var property in properties)
            {
                yield return property;
            }
        }

        private static IEnumerable<LogEvent> Enumerate(LogEvent logEvent)
        {
            yield return logEvent;
        }

        private static Dictionary<string, JsonElement> ReadAttributes(JsonElement attributes) =>
            attributes.EnumerateArray().ToDictionary(
                attribute => attribute.GetProperty("key").GetString(),
                attribute => attribute.GetProperty("value"));

        private static JsonElement ReadSingleRecord(JsonDocument document) =>
            document.RootElement.GetProperty("resourceLogs")[0]
                .GetProperty("scopeLogs")[0]
                .GetProperty("logRecords")[0];

        private sealed class CustomPropertyValue : LogEventPropertyValue
        {
            public override void Render(TextWriter output, string format, IFormatProvider formatProvider)
            {
                output.Write("custom-value");
            }
        }

        private sealed class ThrowingClientFactory : IHttpClientFactory
        {
            public HttpClient CreateClient(string name)
            {
                throw new InvalidOperationException("client factory failure");
            }
        }
    }
}
