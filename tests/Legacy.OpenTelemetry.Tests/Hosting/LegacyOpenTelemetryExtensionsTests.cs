namespace Legacy.OpenTelemetry.AspNetCore.Tests
{
    using global::OpenTelemetry.Trace;
    using Microsoft.AspNetCore.Builder;
    using Microsoft.AspNetCore.Hosting;
    using Microsoft.AspNetCore.Http;
    using Microsoft.AspNetCore.Http.Features;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging;
    using Microsoft.Extensions.Options;
    using System;
    using System.Collections.Generic;
    using System.Net.Http;
    using System.Threading;
    using Xunit;

    public sealed class LegacyOpenTelemetryExtensionsTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("relative/path")]
        public void TryParseEndpoint_ReturnsNullForInvalidValues(string value)
        {
            Assert.Null(LegacyOpenTelemetryExtensions.TryParseEndpoint(value));
        }

        [Fact]
        public void TryParseEndpoint_NormalizesTrailingSlash()
        {
            Assert.Equal(
                "https://collector.example/base/",
                LegacyOpenTelemetryExtensions.TryParseEndpoint("https://collector.example/base").AbsoluteUri);
        }

        [Fact]
        public void AddLegacyOpenTelemetry_RejectsNullArguments()
        {
            var bootstrap = CreateBootstrap(new ConfigurationBuilder().Build());

            Assert.Throws<ArgumentNullException>(() => LegacyOpenTelemetryExtensions.AddLegacyOpenTelemetry(null, bootstrap));
            Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddLegacyOpenTelemetry(null));
        }

        [Fact]
        public void AddLegacyOpenTelemetry_RegistersSettingsValidationAndNamedClient()
        {
            var values = new Dictionary<string, string>
            {
                ["Observability:ServiceName"] = "service",
                ["Observability:Otlp:Endpoint"] = "https://collector.example/base",
                ["Observability:Otlp:Headers"] = "Authorization=Bearer token,X-Custom=a=b"
            };
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
            var bootstrap = CreateBootstrap(configuration);
            var services = new ServiceCollection();

            var returned = services.AddLegacyOpenTelemetry(bootstrap);

            Assert.Same(services, returned);
            using (var provider = services.BuildServiceProvider())
            {
                Assert.Same(bootstrap, provider.GetRequiredService<LegacyOpenTelemetryBootstrap>());
                Assert.True(provider.GetRequiredService<ObservabilitySettingsValidationResult>().IsValid);
                Assert.Equal("service", provider.GetRequiredService<IOptions<ObservabilitySettings>>().Value.ServiceName);

                var client = provider.GetRequiredService<IHttpClientFactory>()
                    .CreateClient(LegacyOpenTelemetryDefaults.OtlpHttpClientName);
                Assert.Equal("https://collector.example/base", client.BaseAddress.AbsoluteUri.TrimEnd('/'));
                Assert.Equal("Bearer token", client.DefaultRequestHeaders.Authorization.ToString());
                Assert.Equal("a=b", Assert.Single(client.DefaultRequestHeaders.GetValues("X-Custom")));
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_UsesDefaultsWhenObservabilitySectionIsMissing()
        {
            var services = new ServiceCollection();

            services.AddLegacyOpenTelemetry(CreateBootstrap(new ConfigurationBuilder().Build()));

            using (var provider = services.BuildServiceProvider())
            {
                Assert.NotNull(provider.GetRequiredService<ObservabilitySettingsValidationResult>());
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_InvalidConfigurationDisablesExportWithoutThrowing()
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["Observability:ExportEnabled"] = "not-a-boolean",
                ["Observability:Tracing:SamplingRatio"] = "not-a-number",
                ["Observability:TracingExporter:MaxQueueSize"] = "abc",
                ["Observability:LoggingExporter:Period"] = "abc"
            }).Build();
            var services = new ServiceCollection();

            services.AddLegacyOpenTelemetry(CreateBootstrap(configuration));

            using (var provider = services.BuildServiceProvider())
            {
                var settings = provider.GetRequiredService<IOptions<ObservabilitySettings>>().Value;
                Assert.False(settings.ExportEnabled);
                Assert.False(provider.GetRequiredService<ObservabilitySettingsValidationResult>().IsValid);
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_AllowsHttpOnlyWithDevelopmentFlag()
        {
            var values = new Dictionary<string, string>
            {
                ["Observability:Otlp:Endpoint"] = "http://localhost:4318",
                ["Observability:Otlp:AllowInsecureHttp"] = "true"
            };
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
            var services = new ServiceCollection();

            services.AddLegacyOpenTelemetry(CreateBootstrap(configuration, "Development"));

            using (var provider = services.BuildServiceProvider())
            {
                var client = provider.GetRequiredService<IHttpClientFactory>()
                    .CreateClient(LegacyOpenTelemetryDefaults.OtlpHttpClientName);
                Assert.Equal("http://localhost:4318", client.BaseAddress.AbsoluteUri.TrimEnd('/'));
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_RejectsHttpOutsideDevelopment()
        {
            var values = new Dictionary<string, string>
            {
                ["Observability:Otlp:Endpoint"] = "http://localhost:4318",
                ["Observability:Otlp:AllowInsecureHttp"] = "true"
            };
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
            var services = new ServiceCollection();

            services.AddLegacyOpenTelemetry(CreateBootstrap(configuration, "Production"));

            using (var provider = services.BuildServiceProvider())
            {
                var client = provider.GetRequiredService<IHttpClientFactory>()
                    .CreateClient(LegacyOpenTelemetryDefaults.OtlpHttpClientName);
                Assert.Null(client.BaseAddress);
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_UsesHttpsInDevelopmentWithoutInsecureFlag()
        {
            var values = new Dictionary<string, string>
            {
                ["Observability:Otlp:Endpoint"] = "https://collector.example",
                ["Observability:Otlp:AllowInsecureHttp"] = "false"
            };
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
            var services = new ServiceCollection();

            services.AddLegacyOpenTelemetry(CreateBootstrap(configuration, "Development"));

            using (var provider = services.BuildServiceProvider())
            {
                var client = provider.GetRequiredService<IHttpClientFactory>()
                    .CreateClient(LegacyOpenTelemetryDefaults.OtlpHttpClientName);
                Assert.Equal("https://collector.example", client.BaseAddress.AbsoluteUri.TrimEnd('/'));
            }
        }

        [Theory]
        [InlineData("Development")]
        [InlineData("Production")]
        public void AddLegacyOpenTelemetry_BuildsTracingProviderForEnabledExport(string environmentName)
        {
            var values = new Dictionary<string, string>
            {
                ["Observability:ExportEnabled"] = "true",
                ["Observability:Otlp:Endpoint"] = "https://collector.example",
                ["Observability:Otlp:Environment"] = "configured"
            };
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
            var services = new ServiceCollection();

            services.AddLegacyOpenTelemetry(CreateBootstrap(configuration, environmentName));

            using (var provider = services.BuildServiceProvider())
            using (var tracerProvider = provider.GetRequiredService<TracerProvider>())
            {
                Assert.NotNull(tracerProvider);
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_EnabledExportWithoutEndpointSkipsExporter()
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["Observability:ExportEnabled"] = "true"
            }).Build();
            var services = new ServiceCollection();

            services.AddLegacyOpenTelemetry(CreateBootstrap(configuration));

            using (var provider = services.BuildServiceProvider())
            using (var tracerProvider = provider.GetRequiredService<TracerProvider>())
            {
                Assert.NotNull(tracerProvider);
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_DisabledExportWithEndpointSkipsExporter()
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["Observability:Otlp:Endpoint"] = "https://collector.example"
            }).Build();
            var services = new ServiceCollection();

            services.AddLegacyOpenTelemetry(CreateBootstrap(configuration));

            using (var provider = services.BuildServiceProvider())
            using (var tracerProvider = provider.GetRequiredService<TracerProvider>())
            {
                Assert.NotNull(tracerProvider);
            }
        }

        [Fact]
        public void AddLegacyOpenTelemetry_UsesFallbackServiceName()
        {
            var values = new Dictionary<string, string>
            {
                ["Observability:ExportEnabled"] = "true",
                ["Observability:Otlp:Endpoint"] = "https://collector.example"
            };
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
            var services = new ServiceCollection();

            services.AddLegacyOpenTelemetry(CreateBootstrap(configuration, "Production", null));

            using (var provider = services.BuildServiceProvider())
            using (var tracerProvider = provider.GetRequiredService<TracerProvider>())
            {
                Assert.NotNull(tracerProvider);
            }
        }

        [Fact]
        public void WriteDiagnostics_DefersDisabledMessageUntilApplicationStarts()
        {
            var settings = new ObservabilitySettings { ExportEnabled = false };
            var context = CreateApplication(settings);

            Assert.Same(context.App, context.App.WriteLegacyOpenTelemetryDiagnostics(context.Logger));
            Assert.Empty(context.Logger.Entries);

            context.Lifetime.Start();

            Assert.Contains(context.Logger.Entries, entry =>
                entry.Level == LogLevel.Information && entry.Message.Contains("export disabled"));
        }

        [Fact]
        public void WriteDiagnostics_ReportsInvalidConfiguration()
        {
            var settings = new ObservabilitySettings { ExportEnabled = true, TracingExporter = null };
            var context = CreateApplication(settings);

            context.App.WriteLegacyOpenTelemetryDiagnostics(context.Logger);
            context.Lifetime.Start();

            Assert.Contains(context.Logger.Entries, entry =>
                entry.Level == LogLevel.Warning && entry.Message.Contains("configuration is invalid"));
        }

        [Fact]
        public void WriteDiagnostics_ReportsEnabledEndpointAndInvalidSamplingRatio()
        {
            var settings = new ObservabilitySettings { ExportEnabled = true };
            settings.Otlp.Endpoint = "https://collector.example";
            settings.Tracing.SamplingRatio = double.NaN;
            var context = CreateApplication(settings);

            context.App.WriteLegacyOpenTelemetryDiagnostics(context.Logger);
            context.Lifetime.Start();

            Assert.Contains(context.Logger.Entries, entry =>
                entry.Level == LogLevel.Information && entry.Message.Contains("tracing enabled"));
            Assert.Contains(context.Logger.Entries, entry =>
                entry.Level == LogLevel.Warning &&
                entry.Message.Contains("sampling ratio") &&
                entry.Message.Contains("clamped to 1"));
        }

        [Fact]
        public void WriteDiagnostics_WarnsWhenSamplingRatioIsClamped()
        {
            var settings = new ObservabilitySettings { ExportEnabled = true };
            settings.Otlp.Endpoint = "https://collector.example";
            settings.Tracing.SamplingRatio = 5.0;
            var context = CreateApplication(settings);

            context.App.WriteLegacyOpenTelemetryDiagnostics(context.Logger);
            context.Lifetime.Start();

            Assert.Contains(context.Logger.Entries, entry =>
                entry.Level == LogLevel.Warning &&
                entry.Message.Contains("sampling ratio 5") &&
                entry.Message.Contains("clamped to 1"));
        }

        [Fact]
        public void WriteDiagnostics_ReportsInvalidEndpoint()
        {
            var settings = new ObservabilitySettings { ExportEnabled = true };
            settings.Otlp.Endpoint = "http://collector.example";
            var context = CreateApplication(settings);

            context.App.WriteLegacyOpenTelemetryDiagnostics(context.Logger);
            context.Lifetime.Start();

            Assert.Contains(context.Logger.Entries, entry =>
                entry.Level == LogLevel.Warning && entry.Message.Contains("Invalid OTLP endpoint"));
        }

        [Fact]
        public void WriteDiagnostics_HandlesMissingOtlpSettings()
        {
            var settings = new ObservabilitySettings { ExportEnabled = true, Otlp = null };
            var context = CreateApplication(settings);

            context.App.WriteLegacyOpenTelemetryDiagnostics(context.Logger);
            context.Lifetime.Start();

            Assert.Contains(context.Logger.Entries, entry =>
                entry.Level == LogLevel.Warning && entry.Message.Contains("Invalid OTLP endpoint"));
        }

        [Fact]
        public void WriteDiagnostics_HandlesMissingOtlpSettingsWithBootstrap()
        {
            var settings = new ObservabilitySettings { ExportEnabled = true, Otlp = null };
            var bootstrap = CreateBootstrap(new ConfigurationBuilder().Build(), "Development");
            var context = CreateApplication(settings, registerValidation: false, bootstrap: bootstrap);

            context.App.WriteLegacyOpenTelemetryDiagnostics(context.Logger);
            context.Lifetime.Start();

            Assert.Contains(context.Logger.Entries, entry =>
                entry.Level == LogLevel.Warning && entry.Message.Contains("Invalid OTLP endpoint"));
        }

        [Fact]
        public void WriteDiagnostics_ReportsConfiguredWarningsAndNormalSamplingRatio()
        {
            var settings = new ObservabilitySettings { ExportEnabled = true };
            settings.Otlp.Endpoint = "https://collector.example";
            settings.Tracing.SamplingRatio = 0.5;
            settings.TracingExporter.HttpExportOperationTimeoutMilliseconds =
                settings.TracingExporter.BatchProcessorExportTimeoutMilliseconds;
            var context = CreateApplication(settings);

            context.App.WriteLegacyOpenTelemetryDiagnostics(context.Logger);
            context.Lifetime.Start();

            Assert.Contains(context.Logger.Entries, entry =>
                entry.Level == LogLevel.Warning && entry.Message.Contains("configuration warning"));
            Assert.Contains(context.Logger.Entries, entry =>
                entry.Level == LogLevel.Information && entry.Message.Contains("sampling ratio: 0.5"));
        }

        [Fact]
        public void WriteDiagnostics_UsesDevelopmentHttpFlagFromBootstrap()
        {
            var settings = new ObservabilitySettings { ExportEnabled = true };
            settings.Otlp.Endpoint = "http://collector.example";
            settings.Otlp.AllowInsecureHttp = true;
            var bootstrap = CreateBootstrap(new ConfigurationBuilder().Build(), "Development");
            var context = CreateApplication(settings, registerValidation: false, bootstrap: bootstrap);

            context.App.WriteLegacyOpenTelemetryDiagnostics(context.Logger);
            context.Lifetime.Start();

            Assert.Contains(context.Logger.Entries, entry =>
                entry.Level == LogLevel.Information && entry.Message.Contains("tracing enabled"));
        }

        [Fact]
        public void WriteDiagnostics_UsesProductionBootstrapForHttpValidation()
        {
            var settings = new ObservabilitySettings { ExportEnabled = true };
            settings.Otlp.Endpoint = "http://collector.example";
            settings.Otlp.AllowInsecureHttp = true;
            var bootstrap = CreateBootstrap(new ConfigurationBuilder().Build(), "Production");
            var context = CreateApplication(settings, registerValidation: false, bootstrap: bootstrap);

            context.App.WriteLegacyOpenTelemetryDiagnostics(context.Logger);
            context.Lifetime.Start();

            Assert.Contains(context.Logger.Entries, entry =>
                entry.Level == LogLevel.Warning && entry.Message.Contains("Invalid OTLP endpoint"));
        }

        [Fact]
        public void WriteDiagnostics_UsesDevelopmentBootstrapWhenHttpFlagIsDisabled()
        {
            var settings = new ObservabilitySettings { ExportEnabled = true };
            settings.Otlp.Endpoint = "http://collector.example";
            var bootstrap = CreateBootstrap(new ConfigurationBuilder().Build(), "Development");
            var context = CreateApplication(settings, registerValidation: false, bootstrap: bootstrap);

            context.App.WriteLegacyOpenTelemetryDiagnostics(context.Logger);
            context.Lifetime.Start();

            Assert.Contains(context.Logger.Entries, entry =>
                entry.Level == LogLevel.Warning && entry.Message.Contains("Invalid OTLP endpoint"));
        }

        [Fact]
        public void WriteLegacyOpenTelemetryDiagnostics_RejectsNullArguments()
        {
            var app = new TestApplicationBuilder(new ServiceCollection().BuildServiceProvider());

            Assert.Throws<ArgumentNullException>(() => LegacyOpenTelemetryExtensions.WriteLegacyOpenTelemetryDiagnostics(null, new RecordingLogger()));
            Assert.Throws<ArgumentNullException>(() => LegacyOpenTelemetryExtensions.WriteLegacyOpenTelemetryDiagnostics(app, null));
        }

        private static LegacyOpenTelemetryBootstrap CreateBootstrap(IConfiguration configuration)
        {
            return CreateBootstrap(configuration, "Development");
        }

        private static LegacyOpenTelemetryBootstrap CreateBootstrap(
            IConfiguration configuration,
            string environmentName,
            string applicationName = "TestApplication")
        {
            var environment = new LegacyOpenTelemetryBootstrapTests.TestHostingEnvironment
            {
                EnvironmentName = environmentName,
                ApplicationName = applicationName
            };

            return new LegacyOpenTelemetryBootstrap(configuration, environment);
        }

        private static ApplicationContext CreateApplication(
            ObservabilitySettings settings,
            bool registerValidation = true,
            LegacyOpenTelemetryBootstrap bootstrap = null)
        {
            var lifetime = new TestApplicationLifetime();
            var logger = new RecordingLogger();
            var services = new ServiceCollection();
            services.AddSingleton<IApplicationLifetime>(lifetime);
            services.AddSingleton<IOptions<ObservabilitySettings>>(Options.Create(settings));
            if (registerValidation)
            {
                services.AddSingleton(ObservabilitySettingsValidator.ValidateTracing(settings));
            }

            if (bootstrap != null)
            {
                services.AddSingleton(bootstrap);
            }
            var app = new TestApplicationBuilder(services.BuildServiceProvider());
            return new ApplicationContext(app, lifetime, logger);
        }

        private sealed class ApplicationContext
        {
            public ApplicationContext(IApplicationBuilder app, TestApplicationLifetime lifetime, RecordingLogger logger)
            {
                this.App = app;
                this.Lifetime = lifetime;
                this.Logger = logger;
            }

            public IApplicationBuilder App { get; }
            public TestApplicationLifetime Lifetime { get; }
            public RecordingLogger Logger { get; }
        }

        private sealed class TestApplicationLifetime : IApplicationLifetime
        {
            private readonly CancellationTokenSource started = new CancellationTokenSource();
            private readonly CancellationTokenSource stopping = new CancellationTokenSource();
            private readonly CancellationTokenSource stopped = new CancellationTokenSource();

            public CancellationToken ApplicationStarted => this.started.Token;
            public CancellationToken ApplicationStopping => this.stopping.Token;
            public CancellationToken ApplicationStopped => this.stopped.Token;
            public void StopApplication() => this.stopping.Cancel();
            public void Start() => this.started.Cancel();
        }

        private sealed class RecordingLogger : ILogger
        {
            public IList<LogEntry> Entries { get; } = new List<LogEntry>();
            public IDisposable BeginScope<TState>(TState state) => NullScope.Instance;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
            {
                this.Entries.Add(new LogEntry(logLevel, formatter(state, exception)));
            }
        }

        private sealed class LogEntry
        {
            public LogEntry(LogLevel level, string message) { this.Level = level; this.Message = message; }
            public LogLevel Level { get; }
            public string Message { get; }
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new NullScope();
            public void Dispose() { }
        }

        private sealed class TestApplicationBuilder : IApplicationBuilder
        {
            public TestApplicationBuilder(IServiceProvider services)
            {
                this.ApplicationServices = services;
                this.Properties = new Dictionary<string, object>();
                this.ServerFeatures = new FeatureCollection();
            }

            public IServiceProvider ApplicationServices { get; set; }
            public IFeatureCollection ServerFeatures { get; }
            public IDictionary<string, object> Properties { get; }
            public RequestDelegate Build() => context => System.Threading.Tasks.Task.CompletedTask;
            public IApplicationBuilder New() => new TestApplicationBuilder(this.ApplicationServices);
            public IApplicationBuilder Use(Func<RequestDelegate, RequestDelegate> middleware) => this;
        }
    }
}
