using System.Diagnostics;
using FoundrySwarm;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace SwarmStudio.Web;

/// <summary>The effective telemetry settings applied at startup.</summary>
internal sealed record StudioTelemetry(bool SensitiveData);

internal static class StudioObservability
{
    internal const string SwarmSource = "ElBruno.MAF.Swarm";
    internal const string ChatSource = "Experimental.Microsoft.Extensions.AI";
    internal const string AgentSource = "Experimental.Microsoft.Agents.AI";

    public static void AddStudioObservability(this IServiceCollection services) =>
        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddSource(SwarmSource, ChatSource, AgentSource)
                .AddProcessor<GenAiErrorMetadata>())
            .WithMetrics(metrics => metrics.AddMeter(ChatSource, AgentSource)
                .AddView("http.client.*", new MetricStreamConfiguration
                {
                    TagKeys = ["http.request.method", "http.response.status_code", "error.type", "network.protocol.version"]
                }));

    public static bool EnableSensitiveData(IHostEnvironment environment, IConfiguration configuration) =>
        environment.IsDevelopment() && bool.TryParse(configuration["Observability:EnableSensitiveData"], out var enabled) && enabled;

    public static AIAgent InstrumentAgent(AIAgent agent, bool enableSensitiveData) => agent.AsBuilder()
        .UseOpenTelemetry(sourceName: AgentSource, configure: telemetry => telemetry.EnableSensitiveData = enableSensitiveData)
        .Build();

    public static IChatClient InstrumentClient(IChatClient client, bool enableSensitiveData) =>
        new FunctionInvokingChatClient(client.AsBuilder()
            .UseOpenTelemetry(sourceName: ChatSource, configure: telemetry => telemetry.EnableSensitiveData = enableSensitiveData)
            .Build())
        {
            MaximumIterationsPerRequest = FoundryModel.MaxToolIterations
        };

    // SDK error descriptions may contain provider payloads. Keep status and error.type, not the message.
    private sealed class GenAiErrorMetadata : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity activity)
        {
            if (activity.Status == ActivityStatusCode.Error &&
                (activity.Source.Name == ChatSource || activity.Source.Name == AgentSource))
            {
                activity.SetStatus(ActivityStatusCode.Error);
            }
        }
    }
}
