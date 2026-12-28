namespace Legacy.OpenTelemetry.Serilog.Tests
{
    using global::Serilog.Core;
    using global::Serilog.Events;
    using global::Serilog.Parsing;
    using System;
    using System.Diagnostics;
    using Xunit;

    public sealed class ActivityEnricherTests
    {
        [Fact]
        public void Enrich_WithoutCurrentActivity_DoesNotAddProperties()
        {
            var logEvent = CreateLogEvent();

            new ActivityEnricher().Enrich(logEvent, new PropertyFactory());

            Assert.Empty(logEvent.Properties);
        }

        [Fact]
        public void Enrich_WithCurrentActivity_AddsCorrelationProperties()
        {
            using (var activity = new Activity("operation"))
            {
                activity.SetIdFormat(ActivityIdFormat.W3C);
                activity.ActivityTraceFlags = ActivityTraceFlags.Recorded;
                activity.Start();
                var logEvent = CreateLogEvent();

                new ActivityEnricher().Enrich(logEvent, new PropertyFactory());

                Assert.Equal(activity.TraceId.ToHexString(), ScalarString(logEvent, "TraceId"));
                Assert.Equal(activity.SpanId.ToHexString(), ScalarString(logEvent, "SpanId"));
                Assert.False(logEvent.Properties.ContainsKey("ParentSpanId"));
                Assert.Equal((int)ActivityTraceFlags.Recorded, ((ScalarValue)logEvent.Properties["TraceFlags"]).Value);
                activity.Stop();
            }
        }

        [Fact]
        public void Enrich_WithChildActivity_AddsParentSpanId()
        {
            using (var parent = new Activity("parent"))
            using (var activity = new Activity("operation"))
            {
                parent.SetIdFormat(ActivityIdFormat.W3C);
                parent.Start();
                activity.Start();
                var logEvent = CreateLogEvent();

                new ActivityEnricher().Enrich(logEvent, new PropertyFactory());

                Assert.Equal(parent.SpanId.ToHexString(), ScalarString(logEvent, "ParentSpanId"));
                activity.Stop();
                parent.Stop();
            }
        }

        [Fact]
        public void Enrich_DoesNotReplaceExistingProperty()
        {
            using (var activity = new Activity("operation"))
            {
                activity.SetIdFormat(ActivityIdFormat.W3C);
                activity.Start();
                var logEvent = CreateLogEvent(new LogEventProperty("TraceId", new ScalarValue("existing")));

                new ActivityEnricher().Enrich(logEvent, new PropertyFactory());

                Assert.Equal("existing", ScalarString(logEvent, "TraceId"));
                activity.Stop();
            }
        }

        private static LogEvent CreateLogEvent(params LogEventProperty[] properties) =>
            new LogEvent(DateTimeOffset.UtcNow, LogEventLevel.Information, null,
                new MessageTemplateParser().Parse("message"), properties);

        private static string ScalarString(LogEvent logEvent, string name) =>
            (string)((ScalarValue)logEvent.Properties[name]).Value;

        private sealed class PropertyFactory : ILogEventPropertyFactory
        {
            public LogEventProperty CreateProperty(string name, object value, bool destructureObjects = false) =>
                new LogEventProperty(name, new ScalarValue(value));
        }
    }
}
