using System.ClientModel.Primitives;
using Azure.AI.Projects;
using Azure.Identity;
using Microsoft.Extensions.AI;

namespace FoundrySwarm;

internal static partial class FoundryModel
{
    public const int MaxToolIterations = 8;

    public static bool IsProjectEndpoint(string value, out Uri endpoint) =>
        Uri.TryCreate(value, UriKind.Absolute, out endpoint!) && endpoint.Scheme == Uri.UriSchemeHttps &&
        endpoint.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) is [.., var api, var projects, _] &&
        api.Equals("api", StringComparison.OrdinalIgnoreCase) && projects.Equals("projects", StringComparison.OrdinalIgnoreCase);

    public static IChatClient Create(Uri endpoint, string deployment, bool disableRetries = false)
    {
        var options = new AIProjectClientOptions();
        if (disableRetries)
        {
            options.RetryPolicy = new ClientRetryPolicy(0);
        }

        var project = new AIProjectClient(endpoint, new AzureCliCredential(), options);
        // The adapter uses the explicit deployment to set the Responses API request model.
#pragma warning disable AAIP002, OPENAI001
        return project.ProjectOpenAIClient.GetProjectResponsesClient().AsIChatClient(deployment);
#pragma warning restore AAIP002, OPENAI001
    }
}
