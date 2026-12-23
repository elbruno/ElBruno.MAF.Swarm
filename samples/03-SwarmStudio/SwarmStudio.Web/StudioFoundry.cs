using ElBruno.MAF.Swarm;
using ElBruno.MAF.Swarm.Dashboard;
using FoundrySwarm;
using Microsoft.Extensions.AI;

namespace SwarmStudio.Web;

/// <summary>The Studio swarm and the provider shown in its toolbar.</summary>
internal sealed record StudioSwarm(SwarmStudioScenario Scenario, SwarmProviderInfo Provider);

internal static class StudioFoundry
{
    public const string ProviderName = "Microsoft Foundry";

    // Reads settings only. Clients and credentials are created when a run starts, never at startup.
    public static StudioSwarm Configure(IConfiguration configuration, Func<Uri, string, SwarmRunRequest, Task<SwarmResult>> run)
    {
        var endpointSetting = configuration["Foundry:Endpoint"]?.Trim();
        var deployment = configuration["Foundry:Deployment"]?.Trim();
        if (string.IsNullOrWhiteSpace(endpointSetting) || string.IsNullOrWhiteSpace(deployment) ||
            !FoundryModel.IsProjectEndpoint(endpointSetting, out var endpoint))
        {
            return new(StudioTemplates.Scenario(_ => throw new InvalidOperationException($"{ProviderName} is not configured.")),
                new SwarmProviderInfo(ProviderName)
                {
                    SetupSteps =
                    [
                        new("Configure your local development environment:", @"dotnet run --file .\setup.cs"),
                        new("Authenticate with Azure:", "az login"),
                        new("Restart Swarm Studio after configuring the application.")
                    ]
                });
        }

        return new(StudioTemplates.Scenario(request => run(endpoint, deployment, request)),
            new SwarmProviderInfo(ProviderName, deployment)
            {
                Note = "Runs use your Azure resources and may incur charges. The Researcher uses the model's knowledge, not web search."
            });
    }

    internal static async Task<SwarmResult> RunAsync(Func<IChatClient> createModel, IServiceProvider services,
        SwarmRunRequest request, bool enableSensitiveData, SwarmOptions? options = null)
    {
        try
        {
            using var model = createModel();
            options ??= FoundryModel.RunOptions;
            await using var writer = RemoteWriter.Create(services, request, options.Timeout);
            var meters = new Dictionary<string, FoundryChatClient>(StringComparer.OrdinalIgnoreCase);
            var telemetry = new List<IDisposable>();
            var swarm = ArticleAgents.Build(name =>
            {
                var meter = meters[name] = new FoundryChatClient(model, name, verbose: false, report: usage =>
                    request.ReportModelMetrics?.Invoke(name, new(usage.Calls, usage.Input, usage.Output, usage.Total,
                        usage.Duration, usage.UsageIncomplete, usage.Failure)
                    {
                        CachedInputTokens = usage.CachedInput,
                        CachedInputIncomplete = usage.CachedInputIncomplete
                    }));
                var client = StudioObservability.InstrumentClient(meter, enableSensitiveData);
                telemetry.Add(client);
                return client;
            }, options, article: false, writer: writer,
                wrapAgent: agent =>
                {
                    var instrumented = StudioObservability.InstrumentAgent(agent, enableSensitiveData);
                    if (instrumented is IDisposable disposable)
                    {
                        telemetry.Add(disposable);
                    }

                    return instrumented;
                });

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
                foreach (var disposable in telemetry)
                {
                    disposable.Dispose();
                }
            }

            return result with
            {
                Agents = [.. result.Agents.Select(agent => agent.Error is null ? agent : agent with { Error = SafeAgentError(agent.Name) })]
            };

            string SafeAgentError(string? name) =>
                name == "writer" ? writer.Error ?? "The remote Writer turn failed." :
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
