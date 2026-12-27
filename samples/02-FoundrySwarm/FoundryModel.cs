using System.ClientModel;
using System.ClientModel.Primitives;
using Azure.AI.Projects;
using Azure.Identity;
using Microsoft.Extensions.AI;
using OpenAI;

namespace FoundrySwarm;

internal static class FoundryModel
{
    public const int MaxToolIterations = 8;

    public static bool IsProjectEndpoint(string value, out Uri endpoint) =>
        Uri.TryCreate(value, UriKind.Absolute, out endpoint!) && endpoint.Scheme == Uri.UriSchemeHttps &&
        endpoint.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) is [.., var api, var projects, _] &&
        api.Equals("api", StringComparison.OrdinalIgnoreCase) && projects.Equals("projects", StringComparison.OrdinalIgnoreCase);

    public static IChatClient Create(Uri endpoint, string deployment, bool disableRetries = false, string? apiKey = null,
        PipelineTransport? apiKeyTransport = null)
    {
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            // API-key authentication uses the resource endpoint; the project route is for Entra authentication.
            if (!IsProjectEndpoint(endpoint.AbsoluteUri, out _) || !endpoint.IsDefaultPort ||
                !endpoint.Host.EndsWith(".services.ai.azure.com", StringComparison.OrdinalIgnoreCase) ||
                endpoint.UserInfo.Length != 0 || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0 ||
                endpoint.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Length != 3)
            {
                throw new ArgumentException("Studio API keys require a standard Azure Foundry project endpoint.", nameof(endpoint));
            }

            var apiKeyOptions = new OpenAIClientOptions
            {
                Endpoint = new Uri(endpoint, "/openai/v1")
            };
            if (apiKeyTransport is not null)
            {
                apiKeyOptions.Transport = apiKeyTransport;
            }

            if (disableRetries)
            {
                apiKeyOptions.RetryPolicy = new ClientRetryPolicy(0);
            }

#pragma warning disable OPENAI001
            return new OpenAIClient(new ApiKeyCredential(apiKey), apiKeyOptions)
                .GetResponsesClient().AsIChatClient(deployment);
#pragma warning restore OPENAI001
        }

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
