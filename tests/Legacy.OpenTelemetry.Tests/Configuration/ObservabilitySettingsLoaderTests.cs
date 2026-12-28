namespace Legacy.OpenTelemetry.Core.Tests
{
    using Microsoft.Extensions.Configuration;
    using System.Collections.Generic;
    using System.Reflection;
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

        [Fact]
        public void Load_NullConfigurationUsesDefaults()
        {
            var result = ObservabilitySettingsLoader.Load(null);

            Assert.NotNull(result.Settings);
            Assert.Empty(result.Errors);
        }

        [Fact]
        public void ReadNullSectionsUseDefaults()
        {
            var errors = new List<string>();
            var loaderType = typeof(ObservabilitySettingsLoader);

            var readBoolean = loaderType.GetMethod("ReadBoolean", BindingFlags.NonPublic | BindingFlags.Static);
            var readInt = loaderType.GetMethod("ReadInt", BindingFlags.NonPublic | BindingFlags.Static);
            var readDouble = loaderType.GetMethod("ReadDouble", BindingFlags.NonPublic | BindingFlags.Static);

            Assert.Equal(true, readBoolean.Invoke(null, new object[] { null, "Enabled", true, errors }));
            Assert.Equal(42, readInt.Invoke(null, new object[] { null, "Limit", 42, errors }));
            Assert.Equal(0.5, readDouble.Invoke(null, new object[] { null, "Ratio", 0.5, errors }));
            Assert.Empty(errors);
        }

        [Fact]
        public void Load_ValidSamplingRatioIsParsed()
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["Observability:Tracing:SamplingRatio"] = "0.5"
            }).Build();

            var result = ObservabilitySettingsLoader.Load(configuration);

            Assert.Equal(0.5, result.Settings.Tracing.SamplingRatio);
            Assert.Empty(result.Errors);
        }

    }
}
