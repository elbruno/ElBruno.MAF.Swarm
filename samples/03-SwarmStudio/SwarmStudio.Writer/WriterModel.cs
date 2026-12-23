using System.Runtime.CompilerServices;
using FoundrySwarm;
using Microsoft.Extensions.AI;

namespace SwarmStudio.Writer;

// Responses hosting streams the agent internally, even for a non-streaming POST.
// Keep one meter per HTTP request, inside the function loop, not on the shared agent.
internal sealed class WriterModel(IChatClient model, IHttpContextAccessor accessor) : DelegatingChatClient(model)
{
    public override object? GetService(Type serviceType, object? serviceKey = null)
    {
        var service = base.GetService(serviceType, serviceKey);
        return service is ChatClientMetadata metadata
            ? new ChatClientMetadata(metadata.ProviderName, null, metadata.DefaultModelId)
            : service;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var context = accessor.HttpContext!;
        if (context.Items[typeof(WriterModel)] is not FoundryChatClient meter)
        {
            meter = new FoundryChatClient(InnerClient, "writer", verbose: false, report: _ => { });
            context.Items[typeof(WriterModel)] = meter;
            context.Response.OnStarting(() =>
            {
                var usage = meter.Snapshot();
                // The protocol has token totals, but normalizes missing counters to zero.
                context.Response.Headers["X-Swarm-Model-Calls"] = usage.Calls.ToString();
                context.Response.Headers["X-Swarm-Model-Ticks"] = usage.Duration.Ticks.ToString();
                if (usage.UsageIncomplete || usage.CachedInputIncomplete || usage.CachedInput is null)
                {
                    context.Response.Headers["X-Swarm-Partial-Usage"] = System.Text.Json.JsonSerializer.Serialize(usage with { Failure = null });
                }

                return Task.CompletedTask;
            });
        }

        // Studio requests complete turns. Use the same metered, sanitized Responses call as the local agents.
        var response = await meter.GetResponseAsync(messages, options, cancellationToken);
        foreach (var update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }
}
