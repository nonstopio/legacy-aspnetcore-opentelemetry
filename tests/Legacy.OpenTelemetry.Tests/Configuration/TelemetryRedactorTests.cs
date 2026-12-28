namespace Legacy.OpenTelemetry.Core.Tests
{
    using Xunit;

    public sealed class TelemetryRedactorTests
    {
        [Theory]
        [InlineData("Authorization")]
        [InlineData("api_key")]
        [InlineData("Connection-String")]
        public void IsSensitiveKey_IsCaseInsensitive(string key)
        {
            Assert.True(TelemetryRedactor.IsSensitiveKey(key));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("ordinary")]
        public void IsSensitiveKey_ReturnsFalseForMissingOrUnknownKeys(string key)
        {
            Assert.False(TelemetryRedactor.IsSensitiveKey(key));
        }

        [Fact]
        public void RedactText_RemovesCommonKeyValueSecrets()
        {
            var redacted = TelemetryRedactor.RedactText(
                "Authorization=Bearer abc123; token: xyz789, user=visible");

            Assert.DoesNotContain("abc123", redacted);
            Assert.DoesNotContain("xyz789", redacted);
            Assert.Contains("[REDACTED]", redacted);
            Assert.Contains("user=visible", redacted);
        }
    }
}
