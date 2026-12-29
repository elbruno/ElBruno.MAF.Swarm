using System.ClientModel;
using System.Net;
using Azure;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.AI;

namespace CollaborativeAgents;

internal enum ModelFailureCategory
{
    Authentication,
    Provider,
    Timeout,
    Client
}

internal sealed record ModelFailure(
    ModelFailureCategory Category,
    string ExceptionType,
    int? StatusCode);

internal sealed class DiagnosticChatClient(
    IChatClient innerClient,
    string agentName,
    Action<string, ModelFailure> reportFailure) : DelegatingChatClient(innerClient)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            reportFailure(agentName, Classify(error));
            throw;
        }
    }

    private static ModelFailure Classify(Exception error)
    {
        var causes = new List<Exception>();
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            causes.Add(current);
        }

        int? status = causes.Select(cause => cause switch
        {
            RequestFailedException request => request.Status,
            ClientResultException response => response.Status,
            HttpRequestException http when http.StatusCode is { } code => (int)code,
            _ => (int?)null
        }).FirstOrDefault(value => value is not null);

        var category = causes.Any(cause => cause is AuthenticationFailedException) || status is (int)HttpStatusCode.Unauthorized or (int)HttpStatusCode.Forbidden
            ? ModelFailureCategory.Authentication
            : causes.Any(cause => cause is RequestFailedException or ClientResultException or HttpRequestException)
                ? ModelFailureCategory.Provider
                : causes.Any(cause => cause is TimeoutException or TaskCanceledException)
                    ? ModelFailureCategory.Timeout
                    : ModelFailureCategory.Client;

        return new(category, causes[0].GetType().Name, status);
    }
}
