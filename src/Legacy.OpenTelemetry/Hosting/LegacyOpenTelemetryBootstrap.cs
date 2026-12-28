namespace Legacy.OpenTelemetry
{
    using Microsoft.AspNetCore.Hosting;
    using Microsoft.Extensions.Configuration;
    using System;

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
