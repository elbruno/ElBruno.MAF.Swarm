using System.Text.Json;
using ElBruno.MAF.Swarm;
using Microsoft.Extensions.AI;
using static HelloSwarm.ScriptedTurn;

namespace HelloSwarm;

// Only the sample knows the article workflow. Each agent responds to its own messages and tool results.
internal static class ArticleSwarm
{
    public const string Objective = "Create a short technical article about building AI applications with .NET.";

    // modelDelay only paces the simulated model calls (for example in Swarm Studio); the default keeps runs instant.
    public static Task<SwarmResult> RunAsync(Action<SwarmEvent>? onEvent = null, CancellationToken cancellationToken = default,
        Action? onChatCall = null, TimeSpan modelDelay = default)
    {
        var writerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writerWaiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var swarm = SwarmBuilder.Create()
            .WithCoordinator(ScriptedChatClient.Agent("Coordinator", Coordinate, onChatCall, modelDelay))
            .AddAgent("researcher", ScriptedChatClient.Agent("Researcher", ResearchAsync, onChatCall, modelDelay))
            .AddAgent("writer", ScriptedChatClient.Agent("Writer", Write, onChatCall, modelDelay))
            .AddAgent("reviewer", ScriptedChatClient.Agent("Reviewer", Review, onChatCall, modelDelay))
            .Build();

        return swarm.RunAsync(Objective, evt =>
        {
            onEvent?.Invoke(evt);
            if (evt is { Kind: SwarmEventKind.AgentStateChanged, AgentName: "writer", AgentState: SwarmAgentState.Waiting, Turn: 1 })
            {
                writerWaiting.TrySetResult();
            }
        }, cancellationToken);

        async Task<ChatResponse> ResearchAsync(ScriptedTurn turn, CancellationToken token)
        {
            if (!turn.IsNewTurn)
            {
                return Say("Research update posted.");
            }

            var input = turn.Input;
            if (input.Messages.FirstOrDefault(message => message.Type == SwarmMessageType.Question) is { } question)
            {
                // Keep the demo deterministic: publish the answer after the writer has gone to sleep.
                await writerWaiting.Task.WaitAsync(token);
                const string finding = "Microsoft.Extensions.AI provides IChatClient for model access. Microsoft Agent Framework adds sessions and tool calling.";
                return Use(
                    Post("Finding", finding, "writer", question.Id, question.TaskId),
                    Call("swarm_complete_task", ("taskId", input.OwnedTasks.Single().Id), ("result", finding)));
            }

            if (!input.Messages.Any(message => message.Type == SwarmMessageType.Assignment))
            {
                return Say("No research assignment in this update.");
            }

            // Both workers start before research can finish; no sleeps or external services are needed.
            await writerStarted.Task.WaitAsync(token);
            return Use(Post("Progress", "Compared provider-neutral chat with agent orchestration.", "coordinator"));
        }

        ChatResponse Write(ScriptedTurn turn)
        {
            var input = turn.Input;
            if (!turn.IsNewTurn)
            {
                if (Claimed(turn.Result("swarm_claim_task")) && turn.Result("swarm_publish") is null)
                {
                    var openTask = input.Messages.Single(message => message.Type == SwarmMessageType.TaskOpened);
                    return Use(Post("Question", "I outlined the article. Which .NET abstractions should I introduce?",
                        "researcher", taskId: openTask.TaskId));
                }

                return Say("Waiting for the next update.");
            }

            if (input.Messages.FirstOrDefault(message => message.Type == SwarmMessageType.TaskOpened) is { } task)
            {
                writerStarted.TrySetResult();
                return Use(Call("swarm_claim_task", ("taskId", task.TaskId)));
            }

            if (input.OwnedTasks.FirstOrDefault() is not { } writingTask)
            {
                return Say("No writing task assigned.");
            }

            if (input.Messages.FirstOrDefault(message => message.Type == SwarmMessageType.Finding) is { } finding)
            {
                var draft = $"# Building AI applications with .NET\n\n{finding.Content}\n\nStart with a small agent that uses a tool to answer a focused question.";
                return Use(Post("Artifact", draft, "reviewer", taskId: writingTask.Id));
            }

            if (input.Messages.FirstOrDefault(message => message.Type == SwarmMessageType.Review) is { } correction)
            {
                const string revised = """
                    # Building AI applications with .NET

                    Start with `IChatClient` from Microsoft.Extensions.AI. It gives your app a common interface for local and cloud chat models.

                    Add Microsoft Agent Framework when your app needs agents that keep conversation state or invoke tools. For example, wrap your chat client in a `ChatClientAgent` and give it a `GetProductDetails` tool. The model can request a lookup, and your .NET code runs the tool and returns the result.

                    Use an offline chat client to test the flow before connecting to a model provider.
                    """;
                return Use(Post("Artifact", revised, "reviewer", correction.Id, writingTask.Id));
            }

            return input.Messages.FirstOrDefault(message => message.Type == SwarmMessageType.Decision) is { } decision
                ? Use(Call("swarm_complete_task", ("taskId", writingTask.Id), ("result", decision.Content)))
                : Say("Waiting for review.");
        }
    }

    private static ChatResponse Coordinate(ScriptedTurn turn)
    {
        if (!turn.IsNewTurn)
        {
            return Say("Coordinator update posted.");
        }

        if (turn.Input.Messages.Any(message => message.Type == SwarmMessageType.Objective))
        {
            return Use(
                Call("swarm_create_task", ("content", "Research provider-neutral AI APIs for .NET."), ("assignee", "researcher")),
                Call("swarm_create_task", ("content", "Draft and revise the technical article.")));
        }

        // Final output is accepted only after every task is completed, so wait for the writer to deliver the approved article.
        return turn.Input.Messages.FirstOrDefault(message => message is { Type: SwarmMessageType.TaskCompleted, Sender: "writer" }) is { } article
            ? Use(Call("swarm_finish", ("output", article.Content)))
            : Say("Waiting for the approved article.");
    }

    private static ChatResponse Review(ScriptedTurn turn)
    {
        if (!turn.IsNewTurn)
        {
            return Say("Review posted.");
        }

        if (turn.Input.Messages.FirstOrDefault(message => message.Type == SwarmMessageType.Artifact) is not { } draft)
        {
            return Say("Waiting for a draft.");
        }

        return draft.ReplyTo is null
            ? Use(Post("Review", "Add a concrete tool-calling example and explain how to test it offline.", "writer", draft.Id, draft.TaskId))
            : Use(Call("swarm_publish", ("content", draft.Content), ("kind", "Decision"),
                ("recipients", new[] { "writer", "coordinator" }), ("replyTo", draft.Id), ("taskId", draft.TaskId)));
    }

    private static FunctionCallContent Post(string kind, string content, string recipient, Guid? replyTo = null, Guid? taskId = null) =>
        Call("swarm_publish", ("content", content), ("kind", kind), ("recipients", new[] { recipient }),
            ("replyTo", replyTo), ("taskId", taskId));
}
