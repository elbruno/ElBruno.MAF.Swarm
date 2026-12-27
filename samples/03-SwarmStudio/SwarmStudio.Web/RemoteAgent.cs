using System.ClientModel;
using System.ClientModel.Primitives;
using System.Diagnostics;
using System.Text.Json;
using ElBruno.MAF.Swarm.Dashboard;
using FoundrySwarm;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Responses;
using SwarmStudio.WorkerDefaults;

namespace SwarmStudio.Web;

/// <summary>Transports one agent turn to its independent Responses service.</summary>
internal sealed class RemoteAgent : DelegatingAIAgent, IAsyncDisposable
{
    private readonly string _name;
    private readonly TurnBridge _bridge;
    private readonly SwarmRunRequest _request;
    private readonly TimeSpan _lifetime;
    private readonly HttpClient _http;
    private readonly CapabilityHandler _handler;
    private readonly UsageDetails _usage = new();
    private int _calls;
    private TimeSpan _duration;
    private bool _partial;
    private bool _missingCache;
    private TaskCompletionSource? _pending;

    public string? Error { get; private set; }

    private RemoteAgent(string name, AIAgent transport, TurnBridge bridge, SwarmRunRequest request,
        TimeSpan lifetime, HttpClient http, CapabilityHandler handler) : base(transport)
    {
        _name = name;
        _bridge = bridge;
        _request = request;
        _lifetime = lifetime;
        _http = http;
        _handler = handler;
    }

    public static RemoteAgent Create(string name, IServiceProvider services, SwarmRunRequest request, TimeSpan lifetime)
    {
        var bridge = services.GetRequiredService<TurnBridge>();
        var inner = services.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler("studio");
        var handler = new CapabilityHandler { InnerHandler = inner };
        var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
#pragma warning disable OPENAI001
        var client = new OpenAIClient(new ApiKeyCredential("unused"), new OpenAIClientOptions
        {
            Endpoint = new Uri($"https://{name}"),
            Transport = new HttpClientPipelineTransport(http),
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
            NetworkTimeout = Timeout.InfiniteTimeSpan
        }).GetResponsesClient().AsIChatClient(name);
#pragma warning restore OPENAI001
        var transport = new ChatClientAgent(client, new ChatClientAgentOptions
        {
            Name = name,
            UseProvidedChatClientAsIs = true
        });
        return new(name, transport, bridge, request, lifetime, http, handler);
    }

    protected override async Task<AgentResponse> RunCoreAsync(IEnumerable<ChatMessage> messages, AgentSession? session,
        AgentRunOptions? options, CancellationToken cancellationToken)
    {
        _pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tools = (options as ChatClientAgentRunOptions)?.ChatOptions?.Tools ?? [];
            using var lease = _bridge.Register(_name, tools, _lifetime, cancellationToken);
            // Each run owns one adapter per worker. The scheduler serializes that worker's turns.
            _handler.Token = lease.Token;
            Activity.Current?.SetTag("swarm.agent.remote", true);
            var response = await base.RunCoreAsync(messages, session, new ChatClientAgentRunOptions(), cancellationToken);
            Report(response);
#pragma warning disable OPENAI001
            var raw = (response.RawRepresentation as ChatResponse)?.RawRepresentation;
            if (raw is not ResponseResult remote)
            {
                throw new RemoteAgentException($"The remote {_name} service returned an invalid Responses result.");
            }

            if (remote.Status != ResponseStatus.Completed)
            {
                throw new RemoteAgentException($"The remote {_name} service ended its turn with status '{remote.Status}'.");
            }
#pragma warning restore OPENAI001
            return response;
        }
        catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Error = Describe(error);
            throw new InvalidOperationException(Error);
        }
        finally
        {
            _handler.Reset();
            _pending.TrySetResult();
        }
    }

    private void Report(AgentResponse response)
    {
        var usage = response.Usage;
        if (_handler.Partial is { } partial)
        {
            usage = new UsageDetails
            {
                InputTokenCount = partial.Input,
                OutputTokenCount = partial.Output,
                TotalTokenCount = partial.Total,
                CachedInputTokenCount = partial.CachedInput
            };
            response.Usage = usage;
            _partial |= partial.UsageIncomplete;
            _missingCache |= partial.CachedInputIncomplete || partial.Input.HasValue && !partial.CachedInput.HasValue;
        }

        _calls += _handler.Calls;
        _duration += _handler.Duration;
        if (usage is not null)
        {
            _usage.Add(usage);
        }

        _partial |= usage is null;
        _request.ReportModelMetrics?.Invoke(_name, new(_calls, _usage.InputTokenCount, _usage.OutputTokenCount,
            _usage.TotalTokenCount, _duration, _partial)
        {
            CachedInputTokens = _usage.CachedInputTokenCount,
            CachedInputIncomplete = _usage.CachedInputTokenCount.HasValue && _missingCache
        });
    }

    protected override IAsyncEnumerable<AgentResponseUpdate> RunCoreStreamingAsync(IEnumerable<ChatMessage> messages,
        AgentSession? session, AgentRunOptions? options, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The Swarm runtime uses non-streaming turns.");

    public async ValueTask DisposeAsync()
    {
        if (_pending is not null)
        {
            await _pending.Task;
        }

        _http.Dispose();
    }

    private string Describe(Exception error)
    {
        for (var cause = error; cause is not null; cause = cause.InnerException)
        {
            switch (cause)
            {
                case RemoteAgentException remote:
                    return remote.Message;
                case HttpRequestException { StatusCode: null }:
                    return $"The remote {_name} service is unavailable.";
                case ClientResultException { Status: > 0 } failure:
                    return $"{WorkerLabel} request failed (HTTP {failure.Status}). Check worker and Blackboard connectivity.";
                case TimeoutException or OperationCanceledException:
                    return $"The remote {_name} service timed out.";
            }
        }

        return $"The remote {_name} service failed.";
    }

    private string WorkerLabel => char.ToUpperInvariant(_name[0]) + _name[1..];

    private sealed class RemoteAgentException(string message) : Exception(message);

    private sealed class CapabilityHandler : DelegatingHandler
    {
        public string? Token { get; set; }
        public int Calls { get; private set; }
        public TimeSpan Duration { get; private set; }
        public AgentUsage? Partial { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = null;
            request.Headers.Remove(SwarmWorker.CapabilityHeader);
            request.Headers.Add(SwarmWorker.CapabilityHeader, Token ?? throw new InvalidOperationException());

            var response = await base.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                var callValues = response.Headers.TryGetValues("X-Swarm-Model-Calls", out var callHeaders) ? callHeaders.ToArray() : [];
                var tickValues = response.Headers.TryGetValues("X-Swarm-Model-Ticks", out var tickHeaders) ? tickHeaders.ToArray() : [];
                if (callValues is not [var callText] || !int.TryParse(callText, out var calls) || calls < 0 ||
                    tickValues is not [var tickText] || !long.TryParse(tickText, out var ticks) || ticks < 0)
                {
                    response.Dispose();
                    throw new InvalidDataException("The remote worker returned invalid usage metadata.");
                }

                Calls = calls;
                Duration = TimeSpan.FromTicks(ticks);
                if (response.Headers.TryGetValues("X-Swarm-Partial-Usage", out var partialValues))
                {
                    try
                    {
                        Partial = JsonSerializer.Deserialize<AgentUsage>(partialValues.Single()) ?? throw new JsonException();
                    }
                    catch (Exception error) when (error is JsonException or InvalidOperationException)
                    {
                        response.Dispose();
                        throw new InvalidDataException("The remote worker returned invalid partial-usage metadata.");
                    }
                }
            }

            return response;
        }

        public void Reset()
        {
            Token = null;
            Calls = 0;
            Duration = TimeSpan.Zero;
            Partial = null;
        }
    }
}
