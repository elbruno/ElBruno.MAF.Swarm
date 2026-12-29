using System.Text.Json;
using ElBruno.MAF.Swarm;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace SwarmStudio.Web;

internal sealed class ExternalReviewerAgent(ExternalResponsesClient client, Action? onTurnFinished = null) : AIAgent
{
    private const string AgentId = "external-reviewer";

    protected override ValueTask<AgentSession> CreateSessionCoreAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<AgentSession>(new ReviewerSession());
    }

    protected override ValueTask<JsonElement> SerializeSessionCoreAsync(AgentSession session,
        JsonSerializerOptions? jsonSerializerOptions, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (session is not ReviewerSession reviewerSession)
        {
            throw new InvalidOperationException("External Reviewer requires its own local MAF session.");
        }

        return ValueTask.FromResult(JsonSerializer.SerializeToElement(
            new SessionState(reviewerSession.Attempted, reviewerSession.TaskId), jsonSerializerOptions));
    }

    protected override ValueTask<AgentSession> DeserializeSessionCoreAsync(JsonElement serializedState,
        JsonSerializerOptions? jsonSerializerOptions, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var state = serializedState.Deserialize<SessionState>(jsonSerializerOptions)
            ?? throw new JsonException("Invalid External Reviewer session state.");
        return ValueTask.FromResult<AgentSession>(ReviewerSession.Restore(state));
    }

    protected override async Task<AgentResponse> RunCoreAsync(IEnumerable<ChatMessage> messages, AgentSession? session,
        AgentRunOptions? options, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (session is not ReviewerSession reviewerSession)
            {
                throw new InvalidOperationException("External Reviewer requires its own local MAF session.");
            }

            if (reviewerSession.Attempted || !TryReadAssignment(messages, out var assignment) ||
                !reviewerSession.TryStart(assignment.TaskId))
            {
                return Reply("No new approved external review was started.");
            }

            var review = await client.ReviewAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!ExternalReviewContext.IsApprovedResult(review.Assessment, review.Finding))
            {
                throw new InvalidDataException("External review returned an unapproved synthetic finding.");
            }

            var completion = GetCompletionTool(options);
            var result = JsonSerializer.Serialize(new { assessment = review.Assessment, finding = review.Finding });
            var arguments = new AIFunctionArguments
            {
                ["taskId"] = assignment.TaskId,
                ["result"] = result
            };

            cancellationToken.ThrowIfCancellationRequested();
            var completionResult = await completion.InvokeAsync(arguments, cancellationToken).ConfigureAwait(false);
            if (!Succeeded(completionResult))
            {
                throw new InvalidOperationException("External Reviewer could not complete its locally owned task.");
            }

            return new AgentResponse(new ChatMessage(ChatRole.Assistant, $"External review recorded ({review.Assessment})."))
            {
                Usage = review.Usage
            };
        }
        finally
        {
            onTurnFinished?.Invoke();
        }
    }

    protected override IAsyncEnumerable<AgentResponseUpdate> RunCoreStreamingAsync(IEnumerable<ChatMessage> messages,
        AgentSession? session, AgentRunOptions? options, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The Swarm runtime uses non-streaming turns.");

    private static AIFunction GetCompletionTool(AgentRunOptions? options)
    {
        if (options is not ChatClientAgentRunOptions { ChatOptions.Tools: { } tools } ||
            tools.OfType<AIFunction>().Any(tool => tool.Name == "swarm_finish"))
        {
            throw new InvalidOperationException("External Reviewer did not receive its local completion-only authority.");
        }

        return tools.OfType<AIFunction>().SingleOrDefault(tool => tool.Name == "swarm_complete_task")
            ?? throw new InvalidOperationException("External Reviewer did not receive the owner-bound completion tool.");
    }

    private static bool Succeeded(object? value) => value switch
    {
        bool result => result,
        JsonElement { ValueKind: JsonValueKind.True } => true,
        JsonElement { ValueKind: JsonValueKind.False } => false,
        _ => false
    };

    private static bool TryReadAssignment(IEnumerable<ChatMessage> messages, out LocalAssignment assignment)
    {
        assignment = default!;
        var prompt = messages.LastOrDefault(message => message.Role == ChatRole.User)?.Text;
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(prompt);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                root.GetProperty("Agent").GetString() != AgentId ||
                root.GetProperty("Objective").GetString() != ExternalReviewContext.Objective ||
                !root.TryGetProperty("Messages", out var messagesElement) ||
                messagesElement.ValueKind != JsonValueKind.Array ||
                !root.TryGetProperty("OwnedTasks", out var tasksElement) ||
                tasksElement.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            var assignedIds = messagesElement.EnumerateArray()
                .Where(message => message.ValueKind == JsonValueKind.Object &&
                    message.TryGetProperty("Type", out var type) && type.GetString() == "Assignment" &&
                    message.TryGetProperty("Sender", out var sender) && sender.GetString() == "coordinator" &&
                    message.TryGetProperty("TaskId", out var taskId) && taskId.ValueKind == JsonValueKind.String &&
                    message.TryGetProperty("Recipients", out var recipients) && recipients.ValueKind == JsonValueKind.Array &&
                    recipients.EnumerateArray().Any(recipient => recipient.GetString() == AgentId))
                .Select(message => Guid.Parse(message.GetProperty("TaskId").GetString()!))
                .ToHashSet();

            var matches = tasksElement.EnumerateArray()
                .Where(task => task.ValueKind == JsonValueKind.Object &&
                    task.TryGetProperty("Id", out var id) && id.ValueKind == JsonValueKind.String &&
                    Guid.TryParse(id.GetString(), out var parsedId) && assignedIds.Contains(parsedId) &&
                    task.TryGetProperty("Owner", out var owner) && owner.GetString() == AgentId &&
                    task.TryGetProperty("State", out var state) && state.GetString() == "Assigned" &&
                    task.TryGetProperty("Content", out var content) && content.ValueKind == JsonValueKind.String &&
                    content.GetString() == ExternalReviewContext.TaskContent)
                .Select(task => new LocalAssignment(Guid.Parse(task.GetProperty("Id").GetString()!)))
                .ToArray();

            if (matches.Length != 1)
            {
                return false;
            }

            assignment = matches[0];
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (KeyNotFoundException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static AgentResponse Reply(string text) => new(new ChatMessage(ChatRole.Assistant, text));

    private sealed record LocalAssignment(Guid TaskId);
    private sealed record SessionState(bool Attempted, Guid? TaskId);

    private sealed class ReviewerSession : AgentSession
    {
        private int _attempted;

        public ReviewerSession() { }

        public ReviewerSession(bool attempted, Guid? taskId)
        {
            _attempted = attempted ? 1 : 0;
            TaskId = taskId;
        }

        public bool Attempted => Volatile.Read(ref _attempted) != 0;

        public bool TryStart(Guid taskId)
        {
            if (Interlocked.CompareExchange(ref _attempted, 1, 0) != 0)
            {
                return false;
            }

            TaskId = taskId;
            return true;
        }

        public Guid? TaskId { get; private set; }

        public static ReviewerSession Restore(SessionState state)
        {
            if (state.Attempted != state.TaskId.HasValue)
            {
                throw new JsonException("Invalid External Reviewer session state.");
            }

            return new(state.Attempted, state.TaskId);
        }
    }
}
