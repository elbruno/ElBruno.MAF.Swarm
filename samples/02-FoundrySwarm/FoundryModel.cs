using Azure.AI.Projects;
using Azure.Identity;
using ElBruno.MAF.Swarm;
using Microsoft.Extensions.AI;

namespace FoundrySwarm;

internal static class FoundryModel
{
    public const int MaxToolIterations = 8;
    public static SwarmOptions RunOptions => new() { MaxConcurrency = 2, MaxTurns = 30, Timeout = TimeSpan.FromMinutes(5) };

    public static bool IsProjectEndpoint(string value, out Uri endpoint) =>
        Uri.TryCreate(value, UriKind.Absolute, out endpoint!) && endpoint.Scheme == Uri.UriSchemeHttps &&
        endpoint.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) is [.., var api, var projects, _] &&
        api.Equals("api", StringComparison.OrdinalIgnoreCase) && projects.Equals("projects", StringComparison.OrdinalIgnoreCase);

    public static IChatClient Create(Uri endpoint, string deployment)
    {
        var project = new AIProjectClient(endpoint, new AzureCliCredential());
        // The adapter uses the explicit deployment to set the Responses API request model.
#pragma warning disable AAIP002, OPENAI001
        return project.ProjectOpenAIClient.GetProjectResponsesClient().AsIChatClient(deployment);
#pragma warning restore AAIP002, OPENAI001
    }
}
