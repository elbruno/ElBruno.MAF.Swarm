using ElBruno.MAF.Swarm;
using ElBruno.MAF.Swarm.Dashboard;
using FoundrySwarm;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace SwarmStudio.Web;

/// <summary>The Studio swarm and the provider shown in its toolbar.</summary>
internal sealed record StudioSwarm(SwarmStudioScenario Scenario, SwarmProviderInfo Provider,
    IReadOnlyList<SwarmObjectiveTemplate> Templates);

internal static class StudioFoundry
{
    public const string ProviderName = "Microsoft Foundry";

    // Reads settings only. Clients and credentials are created when a run starts, never at startup.
    public static StudioSwarm Configure(IConfiguration configuration, Func<Uri, string, SwarmRunRequest, Task<SwarmResult>> run)
    {
        var profile = configuration["SwarmStudio:Profile"]?.Trim();
        if (profile is not null && profile != ExternalReviewContext.Profile)
        {
            throw new InvalidOperationException("SwarmStudio:Profile has an unsupported value.");
        }

        if (profile == ExternalReviewContext.Profile)
        {
            return new(
                StudioTemplates.ExternalReviewerScenario(_ =>
                    throw new InvalidOperationException("External Reviewer execution is disabled in this phase.")),
                new SwarmProviderInfo("External Reviewer")
                {
                    SetupSteps =
                    [
                        new("Execution is disabled in this phase. The profile is available for offline deterministic tests only.")
                    ]
                },
                StudioTemplates.ExternalReviewerObjectives);
        }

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
                        new("Configure your local development environment:", @"dotnet .\setup.cs"),
                        new("For default authentication only, sign in with Azure CLI:", "az login"),
                        new("Restart Swarm Studio after configuring the application.")
                    ]
                }, StudioTemplates.Objectives);
        }

        return new(StudioTemplates.Scenario(request => run(endpoint, deployment, request), deployment),
            new SwarmProviderInfo(ProviderName, deployment)
            {
                Note = "Runs use your Azure resources and may incur charges. The Researcher uses the model's knowledge, not web search."
            }, StudioTemplates.Objectives);
    }

    internal static async Task<SwarmResult> RunAsync(Func<IChatClient> createModel, IServiceProvider services,
        SwarmRunRequest request, bool enableSensitiveData, SwarmOptions? options = null, AIAgent? externalReviewer = null)
    {
        try
        {
            if (externalReviewer is not null && request.Objective != ExternalReviewContext.Objective)
            {
                throw new InvalidOperationException("External Reviewer accepts only the approved synthetic objective.");
            }

            using var model = createModel();
            options ??= ArticleAgents.RunOptions;
            await using var researcher = RemoteAgent.Create("researcher", services, request, options.Timeout);
            await using var writer = RemoteAgent.Create("writer", services, request, options.Timeout);
            await using var reviewer = RemoteAgent.Create("reviewer", services, request, options.Timeout);
            var meter = new FoundryChatClient(model, "coordinator", verbose: false, report: usage =>
                request.ReportModelMetrics?.Invoke("coordinator", new(usage.Calls, usage.Input, usage.Output, usage.Total,
                    usage.Duration, usage.UsageIncomplete, usage.Failure)
                {
                    CachedInputTokens = usage.CachedInput,
                    CachedInputIncomplete = usage.CachedInputIncomplete
                }));
            using var client = StudioObservability.InstrumentClient(meter, enableSensitiveData);
            IDisposable? telemetry = null;
            var swarm = ArticleAgents.Build(name => name == "coordinator" ? client :
                throw new InvalidOperationException($"The {name} agent must be hosted by its Aspire worker service."),
                options, article: false, wrapAgent: agent =>
                {
                    var coordinator = StudioObservability.InstrumentAgent(agent, enableSensitiveData);
                    telemetry = coordinator as IDisposable;
                    return coordinator;
                }, researcher: researcher, writer: writer, reviewer: reviewer, externalReviewer: externalReviewer,
                coordinatorInstructions: externalReviewer is null ? null :
                    ArticleAgentInstructions.Coordinator(article: false) + "\n\n" + StudioTemplates.ExternalReviewerCoordinatorInstructions);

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
                await meter.CloseAsync();
                telemetry?.Dispose();
            }

            return result with
            {
                Agents = [.. result.Agents.Select(agent => agent.Error is null ? agent : agent with { Error = SafeAgentError(agent.Name) })]
            };

            string SafeAgentError(string? name) =>
                name == "researcher" ? researcher.Error ?? "The remote Researcher turn failed." :
                name == "writer" ? writer.Error ?? "The remote Writer turn failed." :
                name == "reviewer" ? reviewer.Error ?? "The remote Reviewer turn failed." :
                name == "coordinator" && meter.Snapshot().Failure is { } failure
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
