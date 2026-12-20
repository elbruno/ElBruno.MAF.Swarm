using System.ClientModel;
using System.Text.Json;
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
                return $"Azure CLI authentication failed. Verify az login has an active session for this project. {cause.Message}";
            }

            if (cause is ClientResultException failure && failure.Status > 0)
            {
                var hint = failure.Status switch
                {
                    401 => " Verify the Azure CLI session and the project tenant.",
                    403 => " Verify the signed-in account has inference permissions on the Foundry project.",
                    404 => " Verify Foundry:Endpoint and the exact Foundry:Deployment name.",
                    429 => " Wait or check deployment quota before another run.",
                    _ => ""
                };
                return $"Foundry request failed (HTTP {failure.Status}). {ProviderError(failure)}{hint}";
            }
        }

        var inner = error.InnerException is { } next ? $" Inner: {next.GetType().Name}: {next.Message}" : "";
        return $"Foundry request failed ({error.GetType().Name}: {error.Message}).{inner}";
    }

    // Reads only the provider error body and request ID; request payloads and authorization headers are never included.
    private static string ProviderError(ClientResultException failure)
    {
        var response = failure.GetRawResponse();
        var details = new List<string>();
        try
        {
            using var document = JsonDocument.Parse(response?.Content ?? BinaryData.Empty);
            if (document.RootElement.TryGetProperty("error", out var body) && body.ValueKind == JsonValueKind.Object)
            {
                foreach (var name in (string[])["code", "message", "param", "type"])
                {
                    if (body.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                    {
                        details.Add($"{name}: {value.GetString()}");
                    }
                }
            }
        }
        catch (Exception parseError) when (parseError is JsonException or ArgumentException)
        {
        }

        if (details.Count == 0)
        {
            details.Add($"message: {failure.Message}");
        }

        foreach (var header in (string[])["x-request-id", "apim-request-id"])
        {
            if (response?.Headers.TryGetValue(header, out var id) == true)
            {
                details.Add($"{header}: {id}");
                break;
            }
        }

        return string.Join(" | ", details) + ".";
    }
}
