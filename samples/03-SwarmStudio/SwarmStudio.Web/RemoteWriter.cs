using System.ClientModel;
using System.ClientModel.Primitives;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using ElBruno.MAF.Swarm.Dashboard;
using FoundrySwarm;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Responses;

namespace SwarmStudio.Web;

// One adapter, conversation and meter per run. Only the remote service executes Writer tools and inference.
internal sealed class RemoteWriter : DelegatingAIAgent, IAsyncDisposable
{
    private readonly TurnBridge _bridge;
    private readonly TurnHandler _handler;
    private readonly HttpClient _http;
    private readonly SwarmRunRequest _request;
    private readonly TimeSpan _lifetime;
    private readonly UsageDetails _usage = new();
    private int _calls;
    private TimeSpan _duration;
    private bool _partial;
    private bool _missingCache;
    private TaskCompletionSource? _pending;

    public string? Error { get; private set; }

    private RemoteWriter(AIAgent transport, TurnBridge bridge, TurnHandler handler, HttpClient http,
        SwarmRunRequest request, TimeSpan lifetime) : base(transport)
    {
        _bridge = bridge;
        _handler = handler;
        _http = http;
        _request = request;
        _lifetime = lifetime;
    }

    public static RemoteWriter Create(IServiceProvider services, SwarmRunRequest request, TimeSpan lifetime)
    {
        var handler = new TurnHandler { InnerHandler = services.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler("studio") };
        var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
#pragma warning disable OPENAI001
        var client = new OpenAIClient(new ApiKeyCredential("unused"), new OpenAIClientOptions
        {
            Endpoint = new Uri("https://writer"),
            Transport = new HttpClientPipelineTransport(http),
            RetryPolicy = new ClientRetryPolicy(0),
            NetworkTimeout = Timeout.InfiniteTimeSpan
        }).GetResponsesClient().AsIChatClient("writer");
#pragma warning restore OPENAI001
        var transport = new ChatClientAgent(client, new ChatClientAgentOptions { Name = "writer", UseProvidedChatClientAsIs = true });
        return new(transport, services.GetRequiredService<TurnBridge>(), handler, http, request, lifetime);
    }

    protected override async Task<AgentResponse> RunCoreAsync(IEnumerable<ChatMessage> messages, AgentSession? session,
        AgentRunOptions? options, CancellationToken cancellationToken)
    {
        _pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tools = (options as ChatClientAgentRunOptions)?.ChatOptions?.Tools ?? [];
            using var lease = _bridge.Register(tools, _lifetime, cancellationToken);
            _handler.Token = lease.Token;
            Activity.Current?.SetTag("swarm.agent.remote", true);
            var response = await base.RunCoreAsync(messages, session, new ChatClientAgentRunOptions(), cancellationToken);
#pragma warning disable OPENAI001
            Report(response);
            // A failed Responses invocation can still return HTTP 200.
            if ((response.RawRepresentation as ChatResponse)?.RawRepresentation is not ResponseResult { Status: ResponseStatus.Completed })
            {
                throw new InvalidOperationException();
            }
#pragma warning restore OPENAI001
            return response;
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            Error = error switch
            {
                HttpRequestException => "The remote Writer is unavailable. Check the Aspire resources.",
                ClientResultException failure => $"Writer request failed (HTTP {failure.Status}). Check Writer and Blackboard connectivity.",
                TimeoutException or OperationCanceledException => "The remote Writer timed out.",
                _ => "The remote Writer failed. Check its deployment and Blackboard connection."
            };
            throw new InvalidOperationException(Error);
        }
        finally
        {
            _handler.Token = null;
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
        _request.ReportModelMetrics?.Invoke("writer", new(_calls, _usage.InputTokenCount, _usage.OutputTokenCount,
            _usage.TotalTokenCount, _duration, _partial)
        {
            CachedInputTokens = _usage.CachedInputTokenCount,
            CachedInputIncomplete = _usage.CachedInputTokenCount.HasValue && _missingCache
        });
    }

    protected override IAsyncEnumerable<AgentResponseUpdate> RunCoreStreamingAsync(IEnumerable<ChatMessage> messages,
        AgentSession? session, AgentRunOptions? options, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Swarm runs non-streaming turns.");

    public async ValueTask DisposeAsync()
    {
        if (_pending is not null)
        {
            await _pending.Task;
        }

        _http.Dispose();
    }

    // Replace the SDK's placeholder Authorization before dispatch. Never forward a provider credential.
    private sealed class TurnHandler : DelegatingHandler
    {
        public string? Token { get; set; }
        public int Calls { get; private set; }
        public TimeSpan Duration { get; private set; }
        public AgentUsage? Partial { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token ?? throw new InvalidOperationException());
            var response = await base.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                var headers = response.Headers;
                try
                {
                    Calls = int.Parse(headers.GetValues("X-Swarm-Model-Calls").Single());
                    Duration = TimeSpan.FromTicks(long.Parse(headers.GetValues("X-Swarm-Model-Ticks").Single()));
                    Partial = headers.TryGetValues("X-Swarm-Partial-Usage", out var value)
                        ? JsonSerializer.Deserialize<AgentUsage>(value.Single()) : null;
                }
                catch
                {
                    response.Dispose();
                    throw;
                }
            }

            return response;
        }
    }
}
