using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace ElBruno.MAF.Swarm;

internal static class SwarmTools
{
    public static ChatClientAgentRunOptions Create(Blackboard board, string agent, bool isCoordinator,
        Action<string, bool, string?> report, CancellationToken cancellationToken)
    {
        List<AITool> tools =
        [
            AIFunctionFactory.Create(
                (string content, string kind = "Finding", string[]? recipients = null, Guid? replyTo = null, Guid? taskId = null) =>
                    Invoke("swarm_publish", () => board.Publish(agent, content, kind, recipients, replyTo, taskId)),
                "swarm_publish",
                "Publish a public message. Choose Question, Answer, Progress, Finding, Decision, Artifact, Review, Blocked, Completed or Error. " +
                "Set recipients to an array of participant names for direct mentions, or omit it to broadcast. Use replyTo and taskId to correlate work."),
            AIFunctionFactory.Create(
                (long afterSequence = 0, bool relevantOnly = false) =>
                    Invoke("swarm_read_messages", () => board.ReadMessages(afterSequence, relevantOnly ? agent : null)),
                "swarm_read_messages",
                "Read up to 50 public messages after the given sequence number. Optionally restrict the results to broadcasts and mentions relevant to you."),
            AIFunctionFactory.Create(
                (string content, string? assignee = null) =>
                    Invoke("swarm_create_task", () => board.CreateTask(agent, content, assignee)),
                "swarm_create_task",
                "Create a task. Set assignee to a participant's name to assign it, or omit it to make the task open for claiming."),
            AIFunctionFactory.Create(
                (Guid taskId) => Invoke("swarm_claim_task", () => board.ClaimTask(agent, taskId)),
                "swarm_claim_task",
                "Claim an open task (TaskOpened) before working on it. Assigned tasks are already yours; no claim is needed. " +
                "Returns success, status (Claimed, AlreadyOwnedByYou, OwnedByAnotherAgent, AlreadyCompleted, TaskNotFound), owner and message. " +
                "Do the work only when success is true."),
            AIFunctionFactory.Create(
                (Guid taskId, string result) => Invoke("swarm_complete_task", () => board.CompleteTask(agent, taskId, result)),
                "swarm_complete_task",
                "Mark a task you own complete and share its result with its creator. Returns false if you cannot complete the task.")
        ];

        if (isCoordinator)
        {
            tools.Add(AIFunctionFactory.Create(
                (string output) => Invoke("swarm_finish", () => board.SetOutput(agent, output) is { } rejection
                    ? new FinishResult(false, rejection)
                    : new FinishResult(true, "Final output accepted.")),
                "swarm_finish",
                "Submit the final public output when the objective is satisfied. It is accepted only when every task is completed; " +
                "otherwise it returns accepted=false with the reason and keeps any earlier output. Submitting again replaces the output."));
        }

        return new(new ChatOptions { Tools = tools });

        T Invoke<T>(string name, Func<T> operation)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var result = operation();
                var (succeeded, error) = result switch
                {
                    bool ok => (ok, null),
                    ClaimResult claim => (claim.Success, claim.Success ? null : claim.Message),
                    FinishResult finish => (finish.Accepted, finish.Accepted ? null : finish.Message),
                    _ => (true, (string?)null)
                };
                report(name, succeeded, error);
                return result;
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException)
            {
                report(name, false, error.Message);
                throw;
            }
        }
    }

    private sealed record FinishResult(bool Accepted, string Message);
}
