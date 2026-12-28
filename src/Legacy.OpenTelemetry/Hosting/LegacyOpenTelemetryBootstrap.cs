namespace Legacy.OpenTelemetry
{
    using System;
    using Microsoft.AspNetCore.Hosting;
    using Microsoft.Extensions.Configuration;

    public sealed class LegacyOpenTelemetryBootstrap
    {
        public LegacyOpenTelemetryBootstrap(
            IConfiguration configuration,
            IHostingEnvironment environment)
        {
            this.Configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
            this.Environment = environment ?? throw new ArgumentNullException(nameof(environment));
        }

        internal IConfiguration Configuration { get; }

        internal IHostingEnvironment Environment { get; }

    }
}
