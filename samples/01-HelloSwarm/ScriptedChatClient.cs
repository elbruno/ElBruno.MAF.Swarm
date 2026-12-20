using System.Text.Json;
using System.Text.Json.Serialization;
using ElBruno.MAF.Swarm;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace HelloSwarm;

// This offline model emits function calls; the real MAF client middleware invokes the tools.
// An optional delay simulates model latency for live demos; it never changes the scripted decisions.
internal sealed class ScriptedChatClient(
    Func<ScriptedTurn, CancellationToken, Task<ChatResponse>> respond,
    Action? onCall = null,
    TimeSpan delay = default) : IChatClient
{
    public static AIAgent Agent(string name, Func<ScriptedTurn, ChatResponse> respond, Action? onCall = null, TimeSpan delay = default) =>
        Agent(name, (turn, _) => Task.FromResult(respond(turn)), onCall, delay);

    public static AIAgent Agent(string name, Func<ScriptedTurn, CancellationToken, Task<ChatResponse>> respond, Action? onCall = null,
        TimeSpan delay = default) =>
        new ChatClientAgent(new ScriptedChatClient(respond, onCall, delay), name: name);

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        onCall?.Invoke();
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }

        return await respond(new(messages.ToArray(), options), cancellationToken).ConfigureAwait(false);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("HelloSwarm uses non-streaming model calls.");

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() { }
}

internal sealed class ScriptedTurn(ChatMessage[] history, ChatOptions? options)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { Converters = { new JsonStringEnumConverter() } };
    private readonly int _inputIndex = Array.FindLastIndex(history, message => message.Role == ChatRole.User);

    public IReadOnlyList<ChatMessage> History => history;
    public ChatOptions? Options => options;
    public bool IsNewTurn => _inputIndex == history.Length - 1;
    public TurnInput Input => JsonSerializer.Deserialize<TurnInput>(history[_inputIndex].Text, JsonOptions)
        ?? throw new InvalidOperationException("Expected Swarm input.");

    public JsonElement? Result(string toolName)
    {
        var contents = history.Skip(_inputIndex + 1).SelectMany(message => message.Contents).ToArray();
        var call = contents.OfType<FunctionCallContent>().LastOrDefault(content => content.Name == toolName);
        var result = contents.OfType<FunctionResultContent>().LastOrDefault(content => content.CallId == call?.CallId);
        return result is null ? null : JsonSerializer.SerializeToElement(result.Result);
    }

    // Every result of the tool in this turn, in call order, with the arguments that produced it.
    public (FunctionCallContent Call, JsonElement Result)[] Results(string toolName)
    {
        var contents = history.Skip(_inputIndex + 1).SelectMany(message => message.Contents).ToArray();
        var results = contents.OfType<FunctionResultContent>().ToDictionary(content => content.CallId);
        return [.. contents.OfType<FunctionCallContent>()
            .Where(call => call.Name == toolName && results.ContainsKey(call.CallId))
            .Select(call => (call, JsonSerializer.SerializeToElement(results[call.CallId].Result)))];
    }

    public static bool Claimed(JsonElement? claim) =>
        claim is { ValueKind: JsonValueKind.Object } result && result.GetProperty("success").GetBoolean();

    public static ChatResponse Say(string text) => new(new ChatMessage(ChatRole.Assistant, text));

    public static ChatResponse Use(params FunctionCallContent[] calls) =>
        new(new ChatMessage(ChatRole.Assistant, calls));

    public static FunctionCallContent Call(string tool, params (string Name, object? Value)[] args) =>
        new(Guid.NewGuid().ToString("N"), tool, args.ToDictionary(argument => argument.Name, argument => argument.Value));

    internal sealed record TurnInput(string Objective, string Agent, SwarmMessage[] Messages, SwarmTask[] OwnedTasks);
}
