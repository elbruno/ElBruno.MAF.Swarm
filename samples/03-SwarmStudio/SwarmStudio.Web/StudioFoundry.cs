using ElBruno.MAF.Swarm;
using ElBruno.MAF.Swarm.Dashboard;
using FoundrySwarm;
using Microsoft.Extensions.AI;
using OpenTelemetry;

namespace SwarmStudio.Web;

internal static class StudioFoundry
{
    public static SwarmStudioLiveProvider Configure(IConfiguration configuration)
    {
        var endpointSetting = configuration["Foundry:Endpoint"]?.Trim();
        var deployment = configuration["Foundry:Deployment"]?.Trim();
        if (string.IsNullOrWhiteSpace(endpointSetting) || string.IsNullOrWhiteSpace(deployment) ||
            !FoundryModel.IsProjectEndpoint(endpointSetting, out var endpoint))
        {
            return new("Microsoft Foundry", null)
            {
                UnavailableReason = "Foundry needs a valid project endpoint and deployment. Run dotnet run --file .\\setup.cs from the repository root and authenticate with az login."
            };
        }

        return new("Microsoft Foundry", request => RunAsync(endpoint, deployment, request)) { Deployment = deployment };
    }

    private static async Task<SwarmResult> RunAsync(Uri endpoint, string deployment, SwarmRunRequest request)
    {
        try
        {
            // Studio reports sanitized diagnostics and usage, not provider URLs in outgoing HTTP traces.
            using var suppression = SuppressInstrumentationScope.Begin();
            using var model = FoundryModel.Create(endpoint, deployment);
            var meters = new Dictionary<string, FoundryChatClient>(StringComparer.OrdinalIgnoreCase);
            var swarm = ArticleAgents.Build(name => new FunctionInvokingChatClient(
                meters[name] = new FoundryChatClient(model, name, verbose: false, report: usage =>
                    request.ReportModelMetrics?.Invoke(name, new(usage.Calls, usage.Input, usage.Output, usage.Total,
                        usage.Duration, usage.UsageIncomplete, usage.Failure))))
            {
                MaximumIterationsPerRequest = FoundryModel.MaxToolIterations
            }, FoundryModel.RunOptions, article: false);

            SwarmResult result;
            try
            {
                result = await swarm.RunAsync(request.Objective, evt => request.OnEvent(evt.Error is null ? evt :
                    evt with { Error = SafeAgentError(evt.AgentName) }), request.CancellationToken);
            }
            finally
            {
                // The runtime seals its Blackboard on timeout/cancel. Drain outstanding model calls
                // before releasing the run gate or disposing the shared client.
                await Task.WhenAll(meters.Values.Select(meter => meter.CloseAsync()));
            }

            return result with
            {
                Agents = [.. result.Agents.Select(agent => agent.Error is null ? agent : agent with { Error = SafeAgentError(agent.Name) })]
            };

            string SafeAgentError(string? name) =>
                name is not null && meters.TryGetValue(name, out var meter) && meter.Snapshot().Failure is { } failure
                    ? failure : "The agent could not complete its turn. Check the deployment and tool support.";
        }
        catch (OperationCanceledException) when (request.CancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            throw new InvalidOperationException(FoundryChatClient.SafeFailure(error));
        }
    }
}
