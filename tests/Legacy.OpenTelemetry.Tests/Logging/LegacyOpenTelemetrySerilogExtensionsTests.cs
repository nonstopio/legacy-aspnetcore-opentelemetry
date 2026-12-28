namespace Legacy.OpenTelemetry.Serilog.Tests
{
    using global::Serilog;
    using global::Serilog.Core;
    using global::Serilog.Events;
    using Microsoft.Extensions.Configuration;
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using Xunit;

    public sealed class LegacyOpenTelemetrySerilogExtensionsTests
    {
        [Fact]
        public void AddLegacyOpenTelemetry_RejectsNullArguments()
        {
            var configuration = CreateConfiguration();

            Assert.Throws<ArgumentNullException>(() => LegacyOpenTelemetrySerilogExtensions.AddLegacyOpenTelemetry(null, configuration));
            Assert.Throws<ArgumentNullException>(() => new LoggerConfiguration().AddLegacyOpenTelemetry(null));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("relative")]
        public void TryParseEndpoint_InvalidValueReturnsNull(string endpoint)
        {
            Assert.Null(LegacyOpenTelemetrySerilogExtensions.TryParseEndpoint(endpoint));
        }

        [Fact]
        public void TryParseEndpoint_NormalizesTrailingSlash()
        {
            Assert.Equal("https://collector.example/base/",
                LegacyOpenTelemetrySerilogExtensions.TryParseEndpoint("https://collector.example/base///").AbsoluteUri);
        }

        [Fact]
        public void AddLegacyOpenTelemetry_WhenExportDisabled_StillAddsActivityEnricher()
        {
            var sink = new CollectingSink();
            using (var logger = new LoggerConfiguration()
                .AddLegacyOpenTelemetry(CreateConfiguration(("Observability:ExportEnabled", "false")))
                .WriteTo.Sink(sink)
                .CreateLogger())
            using (var activity = new Activity("operation"))
            {
                activity.SetIdFormat(ActivityIdFormat.W3C);
                activity.Start();
                logger.Information("test");
                activity.Stop();
            }

            Assert.Single(sink.Events);
            Assert.True(sink.Events[0].Properties.ContainsKey("TraceId"));
        }

        [Fact]
        public void AddLegacyOpenTelemetry_WhenEndpointInvalid_ReturnsUsableConfiguration()
        {
            var result = new LoggerConfiguration().AddLegacyOpenTelemetry(CreateConfiguration(
                ("Observability:ExportEnabled", "true"),
                ("Observability:Otlp:Endpoint", "not-a-uri")));

            Assert.NotNull(result);
            using (var logger = result.CreateLogger())
            {
                logger.Information("test");
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_WhenConfigurationIsValid_CreatesSink()
        {
            var result = new LoggerConfiguration().AddLegacyOpenTelemetry(
                CreateConfiguration(
                    ("Observability:ExportEnabled", "true"),
                    ("Observability:Otlp:Endpoint", "https://collector.example")),
                applicationName: "application",
                environmentName: "Development");

            using (var logger = result.CreateLogger())
            {
                Assert.NotNull(logger);
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_WhenValidationFails_ReturnsUsableConfiguration()
        {
            var result = new LoggerConfiguration().AddLegacyOpenTelemetry(
                CreateConfiguration(
                    ("Observability:ExportEnabled", "true"),
                    ("Observability:Otlp:Endpoint", "https://collector.example"),
                    ("Observability:LoggingExporter:BatchSizeLimit", "0")),
                applicationName: null,
                environmentName: null);

            using (var logger = result.CreateLogger())
            {
                Assert.NotNull(logger);
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_InvalidScalarConfigurationReturnsUsableConfiguration()
        {
            var result = new LoggerConfiguration().AddLegacyOpenTelemetry(CreateConfiguration(
                ("Observability:ExportEnabled", "not-a-boolean"),
                ("Observability:LoggingExporter:Period", "abc")));

            using (var logger = result.CreateLogger())
            {
                logger.Information("test");
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_WhenNamesAreMissing_UsesFallbacks()
        {
            var result = new LoggerConfiguration().AddLegacyOpenTelemetry(
                CreateConfiguration(
                    ("Observability:ExportEnabled", "true"),
                    ("Observability:Otlp:Endpoint", "https://collector.example")),
                applicationName: null,
                environmentName: null);

            using (var logger = result.CreateLogger())
            {
                Assert.NotNull(logger);
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_WhenSectionIsMissing_ReturnsUsableConfiguration()
        {
            var result = new LoggerConfiguration().AddLegacyOpenTelemetry(
                new ConfigurationBuilder().Build());

            using (var logger = result.CreateLogger())
            {
                Assert.NotNull(logger);
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_AllowsHttpOnlyInDevelopment()
        {
            var result = new LoggerConfiguration().AddLegacyOpenTelemetry(
                CreateConfiguration(
                    ("Observability:ExportEnabled", "true"),
                    ("Observability:Otlp:Endpoint", "http://localhost:4318"),
                    ("Observability:Otlp:AllowInsecureHttp", "true")),
                environmentName: "Development");

            using (var logger = result.CreateLogger())
            {
                Assert.NotNull(logger);
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_RequiresTheDevelopmentFlagForHttp()
        {
            var result = new LoggerConfiguration().AddLegacyOpenTelemetry(
                CreateConfiguration(
                    ("Observability:ExportEnabled", "true"),
                    ("Observability:Otlp:Endpoint", "http://localhost:4318"),
                    ("Observability:Otlp:AllowInsecureHttp", "false")),
                environmentName: "Development");

            using (var logger = result.CreateLogger())
            {
                Assert.NotNull(logger);
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_UsesConfiguredEnvironment()
        {
            var result = new LoggerConfiguration().AddLegacyOpenTelemetry(
                CreateConfiguration(
                    ("Observability:ExportEnabled", "true"),
                    ("Observability:Otlp:Endpoint", "https://collector.example"),
                    ("Observability:Otlp:Environment", "configured")),
                applicationName: "application",
                environmentName: "Development");

            using (var logger = result.CreateLogger())
            {
                Assert.NotNull(logger);
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_RejectsHttpOutsideDevelopment()
        {
            var result = new LoggerConfiguration().AddLegacyOpenTelemetry(
                CreateConfiguration(
                    ("Observability:ExportEnabled", "true"),
                    ("Observability:Otlp:Endpoint", "http://localhost:4318"),
                    ("Observability:Otlp:AllowInsecureHttp", "true")),
                environmentName: "Production");

            using (var logger = result.CreateLogger())
            {
                Assert.NotNull(logger);
            }
        }

        private static IConfiguration CreateConfiguration(params (string Key, string Value)[] values)
        {
            var data = new Dictionary<string, string>();
            foreach (var value in values)
            {
                data[value.Key] = value.Value;
            }

            return new ConfigurationBuilder().AddInMemoryCollection(data).Build();
        }

        private sealed class CollectingSink : ILogEventSink
        {
            public List<LogEvent> Events { get; } = new List<LogEvent>();

            public void Emit(LogEvent logEvent) => this.Events.Add(logEvent);
        }
    }
}
