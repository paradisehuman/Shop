using System.Diagnostics;
using HotChocolate.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Rebus.OpenTelemetry.Configuration;

namespace Shop.Infrastructure.Monitoring;

/// <summary>
/// Reports requests, queries, events and logs through OpenTelemetry, to the address in OTEL_EXPORTER_OTLP_ENDPOINT.
/// Without that setting, nothing is reported.
/// </summary>
public static class ShopMonitoring
{
    /// <summary>What the shop reports itself, besides what the libraries report.</summary>
    public const string SourceName = "Shop";

    public static readonly ActivitySource Source = new(SourceName);

    public static void AddMonitoring(this WebApplicationBuilder builder)
    {
        if (string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"])) return;

        builder.Services.AddSingleton<ShopMetrics>();
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("shop-api", serviceInstanceId: Environment.MachineName))
            .WithTracing(tracing => tracing
                // A visitor's request can ask not to be traced. We trace it anyway.
                .SetSampler(new ParentBasedSampler(new SkipBackgroundQueries(), remoteParentNotSampled: new AlwaysOnSampler()))
                .AddAspNetCoreInstrumentation(options => options.Filter = context => context.Request.Path != "/health")
                .AddHotChocolateInstrumentation()
                .AddSqlClientInstrumentation()
                .AddRebusInstrumentation()
                .AddSource(SourceName)
                .AddProcessor(new TidyRequests()))
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddSqlClientInstrumentation()
                .AddMeter("System.Runtime", SourceName)
                .AddInstrumentation<ShopMetrics>())
            .WithLogging(null, options => options.IncludeFormattedMessage = true)
            .UseOtlpExporter();
    }

    /// <summary>
    /// The outbox alone asks the database every second, which would bury the requests of customers. A query that belongs to
    /// nothing else comes from such a job.
    /// </summary>
    private class SkipBackgroundQueries : Sampler
    {
        public override SamplingResult ShouldSample(in SamplingParameters span) =>
            new(span.Kind == ActivityKind.Client ? SamplingDecision.Drop : SamplingDecision.RecordAndSample);
    }

    private class TidyRequests : BaseProcessor<Activity>
    {
        private const string Operation = "graphql.operation.name";

        public override void OnEnd(Activity span)
        {
            var operation = span.GetTagItem(Operation) as string;
            if (span.Kind == ActivityKind.Server)
            {
                // All GraphQL requests have the same path, so their name is what tells them apart.
                if (operation is not null) span.DisplayName = $"{span.GetTagItem("http.request.method")} /graphql {operation}";

                // The visitor's address is personal data.
                span.SetTag("client.address", null).SetTag("network.peer.address", null);
            }
            else if (operation is not null && span.Parent?.Kind == ActivityKind.Server)
            {
                // The operation ends before its request does, so it can leave its name there.
                span.Parent.SetTag(Operation, operation);
            }
        }
    }
}
