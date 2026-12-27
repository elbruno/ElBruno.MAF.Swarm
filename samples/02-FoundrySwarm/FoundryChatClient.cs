using System.ClientModel;
using System.Diagnostics;
using System.Text.Json;
using Azure.Identity;
using Microsoft.Extensions.AI;

namespace FoundrySwarm;

internal sealed record AgentUsage(int Calls, long? Input, long? Output, long? Total, TimeSpan Duration, string? Failure,
    bool UsageIncomplete, long? CachedInput = null, bool CachedInputIncomplete = false);

// One metering client per agent. It sits inside that agent's function-invocation loop, so tool follow-up
// requests are counted. The shared underlying model client is owned and disposed by Program.
internal sealed class FoundryChatClient(IChatClient sharedClient, string agent, bool verbose,
    Action<AgentUsage>? report = null) : DelegatingChatClient(sharedClient)
{
    private readonly Lock _gate = new();
    private readonly UsageDetails _usage = new();
    private TimeSpan _duration;
    private int _calls;
    private int _withCompleteUsage;
    // Provider-reported cached input is part of input. It is summed only for calls that reported both values.
    private long? _cachedInput;
    private int _withInput;
    private int _withCachedInput;
    private string? _lastFailure;
    private TaskCompletionSource? _inFlight;
    private bool _closed;

    public override object? GetService(Type serviceType, object? serviceKey = null)
    {
        var service = base.GetService(serviceType, serviceKey);
        // Keep the provider's model metadata without publishing the project address through SDK telemetry.
        return report is not null && service is ChatClientMetadata metadata
            ? new ChatClientMetadata(metadata.ProviderName, providerUri: null, metadata.DefaultModelId)
            : service;
    }

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int call;
        lock (_gate)
        {
            if (_closed)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            call = ++_calls;
            _inFlight = new(TaskCreationOptions.RunContinuationsAsynchronously);
            report?.Invoke(Snapshot());
        }

        var clock = Stopwatch.StartNew();
        try
        {
            var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                if (response.Usage is { } usage)
                {
                    _usage.Add(usage);
                    if (usage is { InputTokenCount: not null, OutputTokenCount: not null, TotalTokenCount: not null })
                    {
                        _withCompleteUsage++;
                    }

                    if (usage.InputTokenCount is { } input)
                    {
                        _withInput++;
                        // A cached count larger than the input is inconsistent; treat it as not reported.
                        if (usage.CachedInputTokenCount is { } cached && cached >= 0 && cached <= input)
                        {
                            _cachedInput = _cachedInput.GetValueOrDefault() + cached;
                            _withCachedInput++;
                        }
                    }
                }
            }

            if (verbose)
            {
                Console.WriteLine($"[{agent}] Model call #{call} | In: {Count(response.Usage?.InputTokenCount)} | " +
                    $"Out: {Count(response.Usage?.OutputTokenCount)} | {clock.Elapsed.TotalSeconds:F1}s");
            }

            return response;
        }
        catch (Exception error) when (error is not OperationCanceledException ||
            report is not null && !cancellationToken.IsCancellationRequested)
        {
            lock (_gate)
            {
                _lastFailure = report is null ? Describe(error) : SafeFailure(error);
            }

            if (verbose)
            {
                Console.WriteLine($"[{agent}] Model call #{call} | Failed | {clock.Elapsed.TotalSeconds:F1}s");
            }

            if (report is not null)
            {
                throw new InvalidOperationException(SafeFailure(error));
            }

            throw;
        }
        finally
        {
            lock (_gate)
            {
                _duration += clock.Elapsed;
                report?.Invoke(Snapshot());
                _inFlight?.TrySetResult();
                _inFlight = null;
            }
        }
    }

    public AgentUsage Snapshot()
    {
        lock (_gate)
        {
            return new(_calls, _usage.InputTokenCount, _usage.OutputTokenCount, _usage.TotalTokenCount,
                _duration, _lastFailure, _withCompleteUsage < _calls, _cachedInput,
                _cachedInput is not null && _withCachedInput < _withInput);
        }
    }

    public Task CloseAsync()
    {
        lock (_gate)
        {
            _closed = true;
            return _inFlight?.Task ?? Task.CompletedTask;
        }
    }

    // The underlying client is shared by every agent, so this wrapper must not dispose it.
    protected override void Dispose(bool disposing)
    {
    }

    internal static string Count(long? value) => value?.ToString("N0") ?? "N/A";

    internal static string SafeFailure(Exception error)
    {
        for (Exception? cause = error; cause is not null; cause = cause.InnerException)
        {
            if (cause is AuthenticationFailedException)
            {
                return "Azure CLI authentication failed. Run az login for the Foundry project tenant.";
            }

            if (cause is TimeoutException or OperationCanceledException)
            {
                return "The Foundry request timed out.";
            }

            if (cause is ClientResultException failure)
            {
                return failure.Status switch
                {
                    401 => "Foundry authentication failed. Check the configured Studio key or, if unset, your az login session and tenant.",
                    403 => "Foundry denied access. Check inference permissions and whether the resource allows your authentication method.",
                    404 => "Foundry project or deployment not found. Check the settings in setup.cs.",
                    408 or 504 => "The Foundry request timed out.",
                    429 => "Foundry rate limit reached. Wait or check deployment quota before another run.",
                    _ => "Foundry rejected the request. Check that the deployment supports the Responses API and function calling."
                };
            }
        }

        return "Foundry execution failed. Check the deployment and its function-calling support.";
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
