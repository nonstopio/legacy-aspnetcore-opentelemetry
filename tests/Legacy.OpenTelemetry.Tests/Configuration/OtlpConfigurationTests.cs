namespace Legacy.OpenTelemetry.Core.Tests
{
    using System;
    using Xunit;

    public sealed class OtlpConfigurationTests
    {
        [Theory]
        [InlineData(null, "1.0.0")]
        [InlineData("2.3.4", "2.3.4")]
        public void GetAssemblyVersion_UsesFallbackWhenVersionIsMissing(string versionText, string expected)
        {
            var version = versionText == null ? null : new Version(versionText);

            Assert.Equal(expected, OtlpConfiguration.GetAssemblyVersion(version));
        }

        [Fact]
        public void ParseHeaders_SplitsAtFirstEqualsAndDecodesValues()
        {
            var headers = OtlpConfiguration.ParseHeaders("X-A=a%2Cb,X-B=x=y");

            Assert.Equal(2, headers.Count);
            Assert.Equal("X-A", headers[0].Key);
            Assert.Equal("a,b", headers[0].Value);
            Assert.Equal("X-B", headers[1].Key);
            Assert.Equal("x=y", headers[1].Value);
        }

        [Fact]
        public void ParseHeaders_TreatsRawCommasAsEntrySeparators()
        {
            var headers = OtlpConfiguration.ParseHeaders("X-A=a,b");

            var header = Assert.Single(headers);
            Assert.Equal("X-A", header.Key);
            Assert.Equal("a", header.Value);
        }

        [Fact]
        public void ParseHeaders_IgnoresEntriesWithoutHeaderNameOrEquals()
        {
            var headers = OtlpConfiguration.ParseHeaders("=value,missingEquals,X-A=value");

            var header = Assert.Single(headers);
            Assert.Equal("X-A", header.Key);
            Assert.Equal("value", header.Value);
        }

        [Fact]
        public void ParseHeaders_AllowsEmptyValue()
        {
            var headers = OtlpConfiguration.ParseHeaders("X-A=");

            var header = Assert.Single(headers);
            Assert.Equal("X-A", header.Key);
            Assert.Equal(string.Empty, header.Value);
        }

        [Fact]
        public void ParseHeaders_RejectsDecodedControlCharacters()
        {
            var headers = OtlpConfiguration.ParseHeaders("X-A=good,X-B=bad%0d%0aInjected: value");

            var header = Assert.Single(headers);
            Assert.Equal("X-A", header.Key);
            Assert.Equal("good", header.Value);
        }

        [Fact]
        public void ParseHeaders_RejectsWhitespaceHeaderName()
        {
            var headers = OtlpConfiguration.ParseHeaders("   =value,X-A=good");

            var header = Assert.Single(headers);
            Assert.Equal("X-A", header.Key);
            Assert.Equal("good", header.Value);
        }

        [Fact]
        public void ParseHeaders_RejectsControlCharactersInHeaderName()
        {
            var headers = OtlpConfiguration.ParseHeaders("X" + '\r' + "Y=bad,X-A=good");

            var header = Assert.Single(headers);
            Assert.Equal("X-A", header.Key);
        }

        [Fact]
        public void TryParseEndpoint_RejectsHttpByDefault()
        {
            Assert.Null(OtlpConfiguration.TryParseEndpoint("http://localhost:4318"));
        }

        [Fact]
        public void TryParseEndpoint_AllowsHttpWhenExplicitlyEnabled()
        {
            var endpoint = OtlpConfiguration.TryParseEndpoint("http://localhost:4318", allowInsecureHttp: true);

            Assert.Equal("http://localhost:4318/", endpoint.AbsoluteUri);
        }
    }
}
