namespace Legacy.OpenTelemetry.Core.Tests
{
    using System.Collections.Generic;
    using Xunit;

    public sealed class ObservabilitySettingsValidationResultTests
    {
        [Fact]
        public void Constructor_ExposesErrorsWarningsAndValidity()
        {
            var valid = new ObservabilitySettingsValidationResult(
                new List<string>(),
                new List<string> { "warning" });
            var invalid = new ObservabilitySettingsValidationResult(
                new List<string> { "error" },
                new List<string>());

            Assert.True(valid.IsValid);
            Assert.Equal("warning", Assert.Single(valid.Warnings));
            Assert.False(invalid.IsValid);
            Assert.Equal("error", Assert.Single(invalid.Errors));
        }
    }
}
