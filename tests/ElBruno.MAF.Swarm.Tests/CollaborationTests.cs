using System.Collections.Concurrent;
using System.Text.Json;
using HelloSwarm;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using static HelloSwarm.ScriptedTurn;

namespace ElBruno.MAF.Swarm.Tests;

public sealed class CollaborationTests
{
    private static readonly SwarmOptions Limits = new() { Timeout = TimeSpan.FromSeconds(10) };

    [Fact]
    public async Task ExistingAgentKeepsItsToolsAndInstructionsWithoutLeakingSwarmTools()
    {
        const string instructions = "Use the existing lookup tool for reference information.";
        const string standalonePrompt = "Look up reference information outside the swarm.";
        var existingToolCalls = 0;
        var requests = new List<ScriptedTurn>();
        var agent = new ChatClientAgent(new ScriptedChatClient((turn, _) =>
        {
            if (!turn.IsNewTurn)
            {
                return Task.FromResult(Say("Lookup finished"));
            }

            requests.Add(turn);
            return Task.FromResult(turn.History[^1].Text == standalonePrompt || turn.Input.Agent == "worker"
                ? Use(Call("existing_tool"))
                : Use(Call("existing_tool"), Finish("done")));
        }), instructions: instructions,
            tools: [AIFunctionFactory.Create(() => Interlocked.Increment(ref existingToolCalls), "existing_tool")]);

        var ct = TestContext.Current.CancellationToken;
        var first = await SwarmBuilder.Create().WithCoordinator(agent).Build(Limits)
            .RunAsync("Coordinate first", cancellationToken: ct);
        var second = await SwarmBuilder.Create()
            .WithCoordinator(ScriptedChatClient.Agent("Coordinator", turn => turn.IsNewTurn
                ? Use(Publish("Question", "Look up reference information", "worker"), Finish("done"))
                : Say("Done")))
            .AddAgent("worker", agent).Build(Limits).RunAsync("Join as a worker", cancellationToken: ct);
        await agent.RunAsync(standalonePrompt, cancellationToken: ct);

        Assert.Equal(SwarmRunStatus.Completed, first.Status);
        Assert.Equal(SwarmRunStatus.Completed, second.Status);
        Assert.Equal(3, existingToolCalls);
        Assert.Collection(requests,
            coordinator =>
            {
                Assert.Contains("existing_tool", ToolNames(coordinator));
                Assert.Contains("swarm_publish", ToolNames(coordinator));
                Assert.Contains("swarm_finish", ToolNames(coordinator));
            },
            worker =>
            {
                Assert.Contains("existing_tool", ToolNames(worker));
                Assert.Contains("swarm_publish", ToolNames(worker));
                Assert.DoesNotContain("swarm_finish", ToolNames(worker));
            },
            standalone => Assert.Equal("existing_tool", Assert.Single(ToolNames(standalone))));
        Assert.All(requests, request => Assert.Equal(instructions, request.Options?.Instructions));

        static IEnumerable<string> ToolNames(ScriptedTurn turn) =>
            turn.Options!.Tools!.OfType<AIFunction>().Select(tool => tool.Name);
    }

    [Fact]
    public async Task RoutesNewMessagesAndKeepsDirectedMessagesPublic()
    {
        var researchInbox = new List<SwarmMessage>();
        var listenerInbox = new List<SwarmMessage>();
        var listenerRead = "";
        var relevantRead = "";
        var events = new List<SwarmEvent>();
        var coordinator = ScriptedChatClient.Agent("Coordinator", turn => !turn.IsNewTurn
            ? Say("Done")
            : turn.Input.Messages.Any(message => message.Type == SwarmMessageType.Objective)
                ? Use(Publish("Question", "direct question", "ReSeArChEr"))
                : Use(Publish("Progress", "broadcast update"), Finish("done")));
        var swarm = SwarmBuilder.Create().WithCoordinator(coordinator)
            .AddAgent("researcher", ScriptedChatClient.Agent("Researcher", turn =>
            {
                if (!turn.IsNewTurn)
                {
                    return Say("Done");
                }

                researchInbox.AddRange(turn.Input.Messages);
                var question = turn.Input.Messages.FirstOrDefault(message => message.Type == SwarmMessageType.Question);
                return question is null ? Say("Saw broadcast") : Use(Call("swarm_publish",
                    ("content", "answer"), ("kind", "Answer"), ("recipients", new[] { "coordinator" }), ("replyTo", question.Id)));
            }))
            .AddAgent("listener", ScriptedChatClient.Agent("Listener", turn =>
            {
                if (turn.IsNewTurn)
                {
                    listenerInbox.AddRange(turn.Input.Messages);
                    return Use(Call("swarm_read_messages"));
                }

                if (turn.Result("swarm_read_messages") is { } all && listenerRead == "")
                {
                    listenerRead = all.GetRawText();
                    return Use(Call("swarm_read_messages", ("relevantOnly", true)));
                }

                relevantRead = turn.Result("swarm_read_messages")?.GetRawText() ?? "";
                return Say("Read the board");
            }))
            .Build(Limits);

        var result = await swarm.RunAsync("Route messages", events.Add, TestContext.Current.CancellationToken);

        Assert.Equal(SwarmRunStatus.Completed, result.Status);
        var directed = Assert.Single(researchInbox, message => message.Type == SwarmMessageType.Question);
        var reply = Assert.Single(result.Messages, message => message.Type == SwarmMessageType.Answer);
        Assert.Equal(directed.Id, reply.ReplyTo);
        Assert.Equal("researcher", Assert.Single(directed.Recipients));
        Assert.Equal("broadcast update", Assert.Single(listenerInbox).Content);
        Assert.Equal(2, researchInbox.Count);
        Assert.Contains("direct question", listenerRead);
        Assert.Contains("broadcast update", relevantRead);
        Assert.DoesNotContain("direct question", relevantRead);
        Assert.Equal(Enumerable.Range(1, result.Messages.Length).Select(i => (long)i), result.Messages.Select(m => m.SequenceNumber));
        Assert.Equal(Enumerable.Range(1, events.Count).Select(i => (long)i), events.Select(e => e.SequenceNumber));
        Assert.All(result.Messages, message => Assert.Equal(result.RunId, message.RunId));
        Assert.All(events, evt => Assert.Equal(result.RunId, evt.RunId));
        Assert.Equal(result.Messages, events.Where(e => e.Kind == SwarmEventKind.MessagePublished).Select(e => e.Message!));
        Assert.Equal(SwarmEventKind.SwarmStarted, events[0].Kind);
        Assert.Equal(result.Status, events[^1].Status);
        Assert.Contains(events, e => e is { Kind: SwarmEventKind.ToolCompleted, ToolName: "swarm_read_messages", ToolSucceeded: true });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SkipsStaleOpenTaskNoticesButDeliversOtherMessages(bool completeTask)
    {
        var idleCalls = 0;
        var readerInbox = new List<SwarmMessage>();
        var swarm = SwarmBuilder.Create()
            .WithCoordinator(ScriptedChatClient.Agent("Coordinator", turn => !turn.IsNewTurn ? Say("Done")
                : turn.Input.Messages.Any(message => message.Type == SwarmMessageType.Objective)
                    ? Use(Call("swarm_create_task", ("content", "Analyze the data")))
                    : turn.Input.Messages.Any(message => message.Type == SwarmMessageType.TaskCompleted)
                        ? Use(Finish("analysis"))
                        : Say("Waiting")))
            .AddAgent("claimant", ScriptedChatClient.Agent("Claimant", turn =>
            {
                var taskId = Assert.Single(turn.Input.Messages).TaskId;
                if (turn.IsNewTurn)
                {
                    return Use(Call("swarm_claim_task", ("taskId", taskId)));
                }

                if (turn.Result("swarm_publish") is not null)
                {
                    return Say("Done");
                }

                var update = Call("swarm_publish", ("content", "Analysis update"), ("recipients", new[] { "reader" }), ("taskId", taskId));
                return completeTask
                    ? Use(Call("swarm_complete_task", ("taskId", taskId), ("result", "analysis")), update)
                    : Use(update);
            }))
            .AddAgent("idle", ScriptedChatClient.Agent("Idle", _ =>
            {
                Interlocked.Increment(ref idleCalls);
                return Say("Nothing to do");
            }))
            .AddAgent("reader", ScriptedChatClient.Agent("Reader", turn =>
            {
                readerInbox.AddRange(turn.Input.Messages);
                return Say("Read the analysis");
            }))
            .Build(Limits with { MaxConcurrency = 1, MaxTurns = 4 });

        var result = await swarm.RunAsync("Skip stale discovery", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(completeTask ? SwarmRunStatus.Completed : SwarmRunStatus.Blocked, result.Status);
        Assert.Equal(0, idleCalls);
        var task = Assert.Single(result.Tasks);
        Assert.Equal(completeTask ? SwarmTaskState.Completed : SwarmTaskState.Assigned, task.State);
        var delivered = Assert.Single(readerInbox);
        Assert.Equal("Analysis update", delivered.Content);
        Assert.Equal(task.Id, delivered.TaskId);
        Assert.Contains(result.Messages, message => message.Type == SwarmMessageType.TaskOpened);
    }

    [Fact]
    public async Task OnlyOneRacingAgentClaimsAndCompletesAnOpenTask()
    {
        var readyToClaim = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var claimsSettled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var contenders = 0;
        var claims = new ConcurrentDictionary<string, bool>();
        var events = new List<SwarmEvent>();
        var swarm = SwarmBuilder.Create()
            .WithCoordinator(ScriptedChatClient.Agent("Coordinator", turn => !turn.IsNewTurn ? Say("Done")
                : turn.Input.Messages.Any(message => message.Type == SwarmMessageType.Objective)
                    ? Use(Call("swarm_create_task", ("content", "Analyze the data")))
                    : turn.Input.Messages.Any(message => message.Type == SwarmMessageType.TaskCompleted)
                        ? Use(Finish("analyzed"))
                        : Say("Waiting")))
            .AddAgent("first", ScriptedChatClient.Agent("First", CompeteAsync))
            .AddAgent("second", ScriptedChatClient.Agent("Second", CompeteAsync))
            .Build(Limits);

        var result = await swarm.RunAsync("Test task ownership", events.Add, TestContext.Current.CancellationToken);

        Assert.Equal(SwarmRunStatus.Completed, result.Status);
        var task = Assert.Single(result.Tasks);
        Assert.Equal(SwarmTaskState.Completed, task.State);
        Assert.Equal(task.Owner, Assert.Single(claims, entry => entry.Value).Key);
        Assert.Single(claims, entry => !entry.Value);
        Assert.Single(events, evt => evt.Kind == SwarmEventKind.TaskClaimed);
        Assert.Single(events, evt => evt.Kind == SwarmEventKind.TaskCompleted);
        Assert.Single(events, evt => evt is { ToolName: "swarm_complete_task", ToolSucceeded: false });
        var published = events.Where(evt => evt.Kind == SwarmEventKind.MessagePublished).ToArray();
        Assert.Equal(result.Messages, published.Select(evt => evt.Message!));
        Assert.Equal(2, published.Count(evt => evt.Message!.Type == SwarmMessageType.Progress));
        Assert.All(published.Where(evt => evt.Message!.Type == SwarmMessageType.Progress), evt => Assert.Equal(1, evt.Turn));
        Assert.Equal(1, Assert.Single(events, evt => evt.Kind == SwarmEventKind.TaskClaimed).Turn);
        Assert.Equal(Enumerable.Range(1, events.Count).Select(i => (long)i), events.Select(evt => evt.SequenceNumber));

        async Task<ChatResponse> CompeteAsync(ScriptedTurn turn, CancellationToken token)
        {
            var input = turn.Input;
            var taskId = Assert.Single(input.Messages).TaskId;
            if (turn.IsNewTurn)
            {
                if (Interlocked.Increment(ref contenders) == 2)
                {
                    readyToClaim.TrySetResult();
                }
                await readyToClaim.Task.WaitAsync(token);
                return Use(Publish("Progress", $"Considering {input.Agent}", "coordinator"),
                    Call("swarm_claim_task", ("taskId", taskId)));
            }

            if (turn.Result("swarm_complete_task") is not null)
            {
                return Say("Done");
            }

            claims[input.Agent] = turn.Result("swarm_claim_task") is { ValueKind: JsonValueKind.True };
            if (claims.Count == 2)
            {
                claimsSettled.TrySetResult();
            }
            await claimsSettled.Task.WaitAsync(token);
            return Use(Call("swarm_complete_task", ("taskId", taskId), ("result", "analysis")));
        }
    }

    [Fact]
    public async Task HelloSwarmWaitsForAReplyAndRevisesBeforeApproval()
    {
        var events = new List<SwarmEvent>();
        var result = await ArticleSwarm.RunAsync(events.Add, TestContext.Current.CancellationToken)
            .WaitAsync(Limits.Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(SwarmRunStatus.Completed, result.Status);
        Assert.Empty(result.Errors);
        Assert.Null(result.ReportedUsage);
        Assert.Equal(4, result.Agents.Length);
        Assert.Equal(2, result.Tasks.Length);
        Assert.All(result.Tasks, task => Assert.Equal(SwarmTaskState.Completed, task.State));
        Assert.Contains(result.Tasks, task => task.Owner == "researcher");
        Assert.Contains(result.Tasks, task => task.Owner == "writer");
        Assert.Single(events, evt => evt is { Kind: SwarmEventKind.TaskAssigned, Task.Owner: "researcher" });
        var waiting = Assert.Single(events, evt => evt is
        { Kind: SwarmEventKind.AgentStateChanged, AgentName: "writer", AgentState: SwarmAgentState.Waiting, Turn: 1 });
        var wake = Assert.Single(events, evt => evt is
        { Kind: SwarmEventKind.AgentStateChanged, AgentName: "writer", AgentState: SwarmAgentState.Running, Turn: 2 });
        var question = Assert.Single(result.Messages, message => message.Type == SwarmMessageType.Question);
        var finding = Assert.Single(events, evt => evt is { Kind: SwarmEventKind.MessagePublished, Message.Type: SwarmMessageType.Finding });
        Assert.Equal(question.Id, finding.Message!.ReplyTo);
        Assert.True(waiting.SequenceNumber < finding.SequenceNumber && finding.SequenceNumber < wake.SequenceNumber);
        var draft = Assert.Single(result.Messages, message => message is { Type: SwarmMessageType.Artifact, ReplyTo: null });
        var review = Assert.Single(result.Messages, message => message.Type == SwarmMessageType.Review);
        var revision = Assert.Single(result.Messages, message => message is { Type: SwarmMessageType.Artifact, ReplyTo: not null });
        var approval = Assert.Single(result.Messages, message => message.Type == SwarmMessageType.Decision);
        Assert.Equal(draft.Id, review.ReplyTo);
        Assert.Equal(review.Id, revision.ReplyTo);
        Assert.Equal(revision.Id, approval.ReplyTo);
        Assert.Equal(revision.Content, result.Output);
    }

    internal static FunctionCallContent Publish(string kind, string content, params string[] recipients) =>
        Call("swarm_publish", ("content", content), ("kind", kind), ("recipients", recipients));

    internal static FunctionCallContent Finish(string output) => Call("swarm_finish", ("output", output));
}
