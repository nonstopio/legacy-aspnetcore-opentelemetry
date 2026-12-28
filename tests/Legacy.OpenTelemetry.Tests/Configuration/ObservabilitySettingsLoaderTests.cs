namespace Legacy.OpenTelemetry.Core.Tests
{
    using System.Collections.Generic;
    using Microsoft.Extensions.Configuration;
    using Xunit;

    public sealed class ObservabilitySettingsLoaderTests
    {
        [Fact]
        public void Load_InvalidScalarsKeepsDefaultsAndReportsErrors()
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["Observability:ExportEnabled"] = "not-a-boolean",
                ["Observability:Tracing:SamplingRatio"] = "not-a-number",
                ["Observability:TracingExporter:MaxQueueSize"] = "abc",
                ["Observability:LoggingExporter:Period"] = "abc"
            }).Build();

            var result = ObservabilitySettingsLoader.Load(configuration);

            Assert.False(result.Settings.ExportEnabled);
            Assert.Equal(1.0, result.Settings.Tracing.SamplingRatio);
            Assert.Equal(2048, result.Settings.TracingExporter.MaxQueueSize);
            Assert.Equal(2000, result.Settings.LoggingExporter.Period);
            Assert.Equal(4, result.Errors.Count);
        }

        [Fact]
        public void Load_NullNestedSectionsUsesDefaults()
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["Observability:Otlp"] = null,
                ["Observability:Tracing"] = null,
                ["Observability:TracingExporter"] = null,
                ["Observability:LoggingExporter"] = null
            }).Build();

            var result = ObservabilitySettingsLoader.Load(configuration);

            Assert.NotNull(result.Settings.Otlp);
            Assert.NotNull(result.Settings.Tracing);
            Assert.NotNull(result.Settings.TracingExporter);
            Assert.NotNull(result.Settings.LoggingExporter);
            Assert.Empty(result.Errors);
        }
    }
}
