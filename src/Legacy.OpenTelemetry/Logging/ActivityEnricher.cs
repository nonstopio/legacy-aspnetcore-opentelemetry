using System.Diagnostics;
using Serilog.Core;
using Serilog.Events;

namespace Legacy.OpenTelemetry
{
    public class ActivityEnricher : ILogEventEnricher
    {
        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
        {
            var activity = Activity.Current;

            if (activity == null)
            {
                return;
            }

            logEvent.AddPropertyIfAbsent(
                propertyFactory.CreateProperty(
                    "TraceId",
                    activity.TraceId.ToHexString()));

            logEvent.AddPropertyIfAbsent(
                propertyFactory.CreateProperty(
                    "SpanId",
                    activity.SpanId.ToHexString()));

            if (activity.ParentSpanId != default(ActivitySpanId))
            {
                logEvent.AddPropertyIfAbsent(
                    propertyFactory.CreateProperty(
                        "ParentSpanId",
                        activity.ParentSpanId.ToHexString()));
            }

            logEvent.AddPropertyIfAbsent(
                propertyFactory.CreateProperty(
                    "TraceFlags",
                    (int)activity.ActivityTraceFlags));
        }
    }
}
