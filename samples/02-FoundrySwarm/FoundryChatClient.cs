using System.ClientModel;
using Azure.Identity;
using Microsoft.Extensions.AI;

namespace FoundrySwarm;

// This client sits inside the function-invocation loop, so follow-up model requests are counted.
internal sealed class FoundryChatClient(IChatClient innerClient) : DelegatingChatClient(innerClient)
{
    private readonly Lock _gate = new();
    private readonly UsageDetails _usage = new();
    private int _calls;
    private string? _lastFailure;

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _calls++;
        }

        try
        {
            var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            if (response.Usage is { } usage)
            {
                lock (_gate)
                {
                    _usage.Add(usage);
                }
            }

            return response;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            lock (_gate)
            {
                _lastFailure = Describe(error);
            }
            throw;
        }
    }

    public (int Calls, long? Input, long? Output, long? Total, string? Failure) Snapshot()
    {
        lock (_gate)
        {
            return (_calls, _usage.InputTokenCount, _usage.OutputTokenCount, _usage.TotalTokenCount, _lastFailure);
        }
    }

    private static string Describe(Exception error)
    {
        for (Exception? cause = error; cause is not null; cause = cause.InnerException)
        {
            if (cause is AuthenticationFailedException)
            {
                return "Azure CLI authentication failed. Verify Azure CLI is installed and az login has an active session for this project.";
            }

            if (cause is ClientResultException failure && failure.Status > 0)
            {
                return failure.Status switch
                {
                    400 or 422 => $"Foundry rejected the request (HTTP {failure.Status}). Verify that the deployment accepts Chat Completions with function calling.",
                    401 => "Foundry rejected authentication (HTTP 401). Verify the Azure CLI session and the project tenant.",
                    403 => "Foundry denied access (HTTP 403). Verify the signed-in account has inference permissions on the Foundry project.",
                    404 => "Endpoint or deployment not found (HTTP 404). Verify Foundry:Endpoint and the exact Foundry:Deployment name.",
                    429 => "Foundry rate-limited the request (HTTP 429). Wait or check deployment quota before another run.",
                    _ => $"Foundry request failed (HTTP {failure.Status})."
                };
            }
        }

        return $"Foundry request failed ({error.GetType().Name}). Check network access and the project endpoint.";
    }
}
