namespace Legacy.OpenTelemetry.Core.Tests
{
    using Xunit;

    public sealed class LegacyOpenTelemetryDefaultsTests
    {
        [Fact]
        public void OtlpHttpClientName_HasStableValue()
        {
            Assert.Equal("otlp-export", LegacyOpenTelemetryDefaults.OtlpHttpClientName);
        }
    }
}
