namespace Legacy.OpenTelemetry.AspNetCore.Tests
{
    using System;
    using System.IO;
    using Microsoft.AspNetCore.Hosting;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.FileProviders;
    using Xunit;

    public sealed class LegacyOpenTelemetryBootstrapTests
    {
        [Fact]
        public void Constructor_RetainsConfigurationAndEnvironment()
        {
            var configuration = new ConfigurationBuilder().Build();
            var environment = new TestHostingEnvironment();

            var bootstrap = new LegacyOpenTelemetryBootstrap(configuration, environment);

            Assert.Same(configuration, bootstrap.Configuration);
            Assert.Same(environment, bootstrap.Environment);
        }

        [Fact]
        public void Constructor_RejectsNullConfiguration()
        {
            Assert.Throws<ArgumentNullException>(
                () => new LegacyOpenTelemetryBootstrap(null, new TestHostingEnvironment()));
        }

        [Fact]
        public void Constructor_RejectsNullEnvironment()
        {
            Assert.Throws<ArgumentNullException>(
                () => new LegacyOpenTelemetryBootstrap(new ConfigurationBuilder().Build(), null));
        }

        internal sealed class TestHostingEnvironment : IHostingEnvironment
        {
            public string EnvironmentName { get; set; } = "Development";

            public string ApplicationName { get; set; } = "TestApplication";

            public string WebRootPath { get; set; } = Directory.GetCurrentDirectory();

            public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

            public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();

            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        }
    }
}
