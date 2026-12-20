using System.ClientModel;
using System.Diagnostics;
using System.Text.Json;
using Azure.Identity;
using Microsoft.Extensions.AI;

namespace FoundrySwarm;

internal sealed record AgentUsage(int Calls, long? Input, long? Output, long? Total, TimeSpan Duration, string? Failure);

// One metering client per agent. It sits inside that agent's function-invocation loop, so tool follow-up
// requests are counted. The shared underlying model client is owned and disposed by Program.
internal sealed class FoundryChatClient(IChatClient sharedClient, string agent, bool verbose) : DelegatingChatClient(sharedClient)
{
    private readonly Lock _gate = new();
    private readonly UsageDetails _usage = new();
    private TimeSpan _duration;
    private int _calls;
    private string? _lastFailure;

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int call;
        lock (_gate)
        {
            call = ++_calls;
        }

        var clock = Stopwatch.StartNew();
        try
        {
            var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                _duration += clock.Elapsed;
                if (response.Usage is { } usage)
                {
                    _usage.Add(usage);
                }
            }

            if (verbose)
            {
                Console.WriteLine($"[{agent}] Model call #{call} | In: {Count(response.Usage?.InputTokenCount)} | " +
                    $"Out: {Count(response.Usage?.OutputTokenCount)} | {clock.Elapsed.TotalSeconds:F1}s");
            }

            return response;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            lock (_gate)
            {
                _duration += clock.Elapsed;
                _lastFailure = Describe(error);
            }

            if (verbose)
            {
                Console.WriteLine($"[{agent}] Model call #{call} | Failed | {clock.Elapsed.TotalSeconds:F1}s");
            }

            throw;
        }
    }

    public AgentUsage Snapshot()
    {
        lock (_gate)
        {
            return new(_calls, _usage.InputTokenCount, _usage.OutputTokenCount, _usage.TotalTokenCount, _duration, _lastFailure);
        }
    }

    // The underlying client is shared by every agent, so this wrapper must not dispose it.
    protected override void Dispose(bool disposing)
    {
    }

    internal static string Count(long? value) => value?.ToString("N0") ?? "N/A";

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
