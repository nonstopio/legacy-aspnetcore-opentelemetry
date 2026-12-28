namespace Legacy.OpenTelemetry.Exporter.Tests
{
    using System.Collections.Generic;
    using Xunit;

    public sealed class OtlpUrlAttributeSanitizerTests
    {
        public static IEnumerable<object[]> UrlAttributes()
        {
            yield return new object[]
            {
                "http.url",
                "https://example.test/path?token=secret&user=42",
                "https://example.test/path"
            };
            yield return new object[] { "url.full", "https://example.test/path#private", "https://example.test/path" };
            yield return new object[] { "url.full", "https://example.test/path?token=secret#private", "https://example.test/path" };
            yield return new object[] { "http.target", "/relative/path?token=secret", "/relative/path" };
            yield return new object[] { "HTTP.URL", "not-a-uri?token=secret", "not-a-uri" };
            yield return new object[] { "http.url", "https://example.test/path%3Fkept?token=secret", "https://example.test/path%3Fkept" };
        }

        [Theory]
        [MemberData(nameof(UrlAttributes))]
        public void TrySanitize_StripsQueryAndFragmentFromUrlAttributes(
            string key,
            string value,
            string expected)
        {
            var included = OtlpUrlAttributeSanitizer.TrySanitize(key, value, out var sanitizedValue);

            Assert.True(included);
            Assert.Equal(expected, sanitizedValue);
        }

        [Fact]
        public void TrySanitize_RemovesQueryAttribute()
        {
            var included = OtlpUrlAttributeSanitizer.TrySanitize(
                "url.query",
                "token=secret",
                out var sanitizedValue);

            Assert.False(included);
            Assert.Equal("token=secret", sanitizedValue);
        }

        [Fact]
        public void TrySanitize_PreservesUnrelatedAttribute()
        {
            var included = OtlpUrlAttributeSanitizer.TrySanitize(
                "custom.attribute",
                "value?is=preserved",
                out var sanitizedValue);

            Assert.True(included);
            Assert.Equal("value?is=preserved", sanitizedValue);
        }

        [Fact]
        public void TrySanitize_PreservesNonStringUrlValue()
        {
            var included = OtlpUrlAttributeSanitizer.TrySanitize("http.url", 42, out var sanitizedValue);

            Assert.True(included);
            Assert.Equal(42, sanitizedValue);
        }

        [Fact]
        public void TrySanitize_PreservesEmptyUrlValue()
        {
            var included = OtlpUrlAttributeSanitizer.TrySanitize("http.url", string.Empty, out var sanitizedValue);

            Assert.True(included);
            Assert.Equal(string.Empty, sanitizedValue);
        }

        [Fact]
        public void TrySanitize_PreservesUrlWithoutQueryOrFragment()
        {
            var included = OtlpUrlAttributeSanitizer.TrySanitize(
                "http.url",
                "https://example.test/path",
                out var sanitizedValue);

            Assert.True(included);
            Assert.Equal("https://example.test/path", sanitizedValue);
        }
    }
}
