using System.Collections.Concurrent;
using HelloSwarm;
using Microsoft.Extensions.AI;
using static ElBruno.MAF.Swarm.Tests.CollaborationTests;
using static HelloSwarm.ScriptedTurn;

namespace ElBruno.MAF.Swarm.Tests;

public sealed class ExecutionTests
{
    private static readonly SwarmOptions Limits = new() { Timeout = TimeSpan.FromSeconds(10) };

    [Fact]
    public void ValidatesRegistrationAndExecutionOptions()
    {
        var coordinator = ScriptedChatClient.Agent("Coordinator", _ => Say("Idle"));
        var worker = ScriptedChatClient.Agent("Worker", _ => Say("Idle"));
        var builder = SwarmBuilder.Create();
        Assert.Throws<InvalidOperationException>(() => builder.Build());
        Assert.Throws<ArgumentNullException>(() => builder.AddAgent("worker", null!));
        Assert.Throws<ArgumentException>(() => builder.AddAgent("@worker", worker));
        Assert.Throws<ArgumentException>(() => builder.AddAgent("swarm", worker));
        builder.WithCoordinator(coordinator).AddAgent("worker", worker);
        Assert.Throws<ArgumentException>(() => builder.AddAgent("WORKER", ScriptedChatClient.Agent("Other", _ => Say("Idle"))));
        Assert.Throws<ArgumentException>(() => builder.AddAgent("other", worker));
        Assert.Throws<InvalidOperationException>(() => builder.WithCoordinator(worker, "other"));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.Build(new() { MaxConcurrency = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.Build(new() { MaxTurns = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.Build(new() { Timeout = TimeSpan.Zero }));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task RunsIndependentAgentsUpToTheConcurrencyLimit(int limit)
    {
        var reachedLimit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWorkers = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var workers = 0;
        var running = new HashSet<string>();
        var peak = 0;
        var builder = SwarmBuilder.Create().WithCoordinator(ScriptedChatClient.Agent("Coordinator", turn =>
            turn.IsNewTurn ? Use(Publish("Progress", "Start"), Finish("done")) : Say("Done")));
        foreach (var name in new[] { "one", "two", "three" })
        {
            builder.AddAgent(name, ScriptedChatClient.Agent(name, async (_, token) =>
            {
                if (Interlocked.Increment(ref workers) == limit)
                {
                    reachedLimit.TrySetResult();
                }

                await releaseWorkers.Task.WaitAsync(token);
                Interlocked.Decrement(ref workers);
                return Say("Done");
            }));
        }

        var ct = TestContext.Current.CancellationToken;
        var run = builder.Build(Limits with { MaxConcurrency = limit }).RunAsync("Run together", evt =>
        {
            if (evt is { Kind: SwarmEventKind.AgentStateChanged, AgentName: not null })
            {
                if (evt.AgentState == SwarmAgentState.Running)
                {
                    Assert.True(running.Add(evt.AgentName));
                    peak = Math.Max(peak, running.Count);
                }
                else
                {
                    running.Remove(evt.AgentName);
                }
            }
        }, ct);

        try
        {
            await reachedLimit.Task.WaitAsync(Limits.Timeout, ct);
            Assert.Equal(limit, Volatile.Read(ref workers));
        }
        finally
        {
            releaseWorkers.TrySetResult();
        }

        var result = await run;
        Assert.Equal(SwarmRunStatus.Completed, result.Status);
        Assert.Equal(limit, peak);
        Assert.All(result.Agents, agent => Assert.Equal(1, agent.Turns));
    }

    [Fact]
    public async Task ReportsFailureAndStillProcessesOtherAgents()
    {
        var swarm = SwarmBuilder.Create().WithCoordinator(ScriptedChatClient.Agent("Coordinator", turn =>
            turn.IsNewTurn ? Use(Publish("Progress", "Start"), Finish("done")) : Say("Done")))
            .AddAgent("broken", ScriptedChatClient.Agent("Broken", _ => throw new InvalidOperationException("Provider failure")))
            .AddAgent("healthy", ScriptedChatClient.Agent("Healthy", _ => Say("Still ran")))
            .Build(Limits);

        var result = await swarm.RunAsync("Handle a failure", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(SwarmRunStatus.Failed, result.Status);
        Assert.Contains("Provider failure", Assert.Single(result.Errors));
        Assert.Contains(result.Agents, agent => agent is { Name: "broken", State: SwarmAgentState.Failed });
        Assert.Contains(result.Agents, agent => agent is { Name: "healthy", LastOutput: "Still ran" });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationAndTimeoutReturnEvenIfAProviderDoesNotStop(bool timeout)
    {
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseProvider = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var events = new List<SwarmEvent>();
        var swarm = SwarmBuilder.Create().WithCoordinator(ScriptedChatClient.Agent("Coordinator", async (_, token) =>
        {
            entered.TrySetResult(token);
            await releaseProvider.Task;
            return Use(Finish("Too late"));
        })).Build(timeout ? Limits with { Timeout = TimeSpan.FromSeconds(1) } : Limits);

        try
        {
            var run = swarm.RunAsync("Wait for cancellation", events.Add, cancel.Token);
            var providerToken = await entered.Task.WaitAsync(Limits.Timeout, TestContext.Current.CancellationToken);
            if (!timeout)
            {
                await cancel.CancelAsync();
            }

            var result = await run.WaitAsync(Limits.Timeout, TestContext.Current.CancellationToken);
            Assert.Equal(timeout ? SwarmRunStatus.TimedOut : SwarmRunStatus.Cancelled, result.Status);
            Assert.True(providerToken.IsCancellationRequested);
            Assert.Equal(SwarmAgentState.Cancelled, Assert.Single(result.Agents).State);
            Assert.Null(result.Output);
            Assert.Equal(result.Status, events[^1].Status);
        }
        finally
        {
            releaseProvider.TrySetResult();
        }
    }

    [Fact]
    public async Task MutualWaitingReturnsBlockedOrCancelledWithoutMoreCalls()
    {
        var ct = TestContext.Current.CancellationToken;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var swarm = SwarmBuilder.Create()
            .WithCoordinator(ScriptedChatClient.Agent("Coordinator", turn => turn.IsNewTurn
                ? Use(Call("swarm_create_task", ("content", "First input"), ("assignee", "first")),
                    Call("swarm_create_task", ("content", "Second input"), ("assignee", "second")))
                : Say("Waiting")))
            .AddAgent("first", ScriptedChatClient.Agent("First", turn => AskOnce(turn, "second")))
            .AddAgent("second", ScriptedChatClient.Agent("Second", turn => AskOnce(turn, "first")))
            .Build(Limits);

        var blocked = await swarm.RunAsync("Mutual waiting", cancellationToken: ct);
        var waiting = new HashSet<string>();
        var cancelled = await swarm.RunAsync("Cancel while waiting", evt =>
        {
            if (evt is { Kind: SwarmEventKind.AgentStateChanged, AgentName: { } agent, AgentState: { } state })
            {
                if (state == SwarmAgentState.Waiting)
                {
                    waiting.Add(agent);
                    if (waiting.Count == 3)
                    {
                        cancel.Cancel();
                    }
                }
                else
                {
                    waiting.Remove(agent);
                }
            }
        }, cancel.Token);

        Assert.Equal(SwarmRunStatus.Blocked, blocked.Status);
        Assert.Equal(SwarmRunStatus.Cancelled, cancelled.Status);
        Assert.All(new[] { blocked, cancelled }, result =>
        {
            Assert.Equal(2, result.Messages.Count(message => message.Type == SwarmMessageType.Question));
            Assert.All(result.Tasks, task => Assert.Equal(SwarmTaskState.Assigned, task.State));
            Assert.InRange(result.Agents.Sum(agent => agent.Turns), 3, 5);
        });
        Assert.All(cancelled.Agents, agent => Assert.Equal(SwarmAgentState.Cancelled, agent.State));

        static ChatResponse AskOnce(ScriptedTurn turn, string other) =>
            turn.IsNewTurn && turn.Input.Messages.Any(message => message.Type == SwarmMessageType.Assignment)
                ? Use(Publish("Question", "I need your input", other))
                : Say("Waiting for input");
    }

    [Fact]
    public async Task CapsRunnableTurnsWithoutPolling()
    {
        var turns = 0;
        var swarm = SwarmBuilder.Create().WithCoordinator(ScriptedChatClient.Agent("Coordinator", turn =>
        {
            if (!turn.IsNewTurn)
            {
                return Say("Queued another turn");
            }

            Interlocked.Increment(ref turns);
            return Use(Publish("Progress", "Wake me up", "coordinator"));
        })).Build(Limits with { MaxTurns = 3 });

        var result = await swarm.RunAsync("Cap work", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(SwarmRunStatus.TurnLimitReached, result.Status);
        Assert.Equal(3, turns);
        Assert.Equal(3, Assert.Single(result.Agents).Turns);
        Assert.Equal(4, result.Messages.Length);
    }

    [Fact]
    public async Task AggregatesOnlyProviderReportedUsage()
    {
        var swarm = SwarmBuilder.Create().WithCoordinator(ScriptedChatClient.Agent("Coordinator", turn =>
        {
            if (!turn.IsNewTurn)
            {
                var reply = Say("Done");
                reply.Usage = new() { InputTokenCount = 3 };
                return reply;
            }

            return turn.Input.Messages.Any(message => message.Type == SwarmMessageType.Objective)
                ? Use(Publish("Progress", "Next", "coordinator"))
                : Use(Finish("done"));
        })).Build(Limits);

        var result = await swarm.RunAsync("Measure reported usage", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(SwarmRunStatus.Completed, result.Status);
        Assert.NotNull(result.ReportedUsage);
        Assert.Equal(6, result.ReportedUsage.InputTokenCount);
        Assert.Null(result.ReportedUsage.OutputTokenCount);
        Assert.Null(result.ReportedUsage.TotalTokenCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QuiescenceIsBlockedWithoutFinalOutputOrWithAnUnresolvedTask(bool hasTask)
    {
        var swarm = SwarmBuilder.Create().WithCoordinator(ScriptedChatClient.Agent("Coordinator", turn =>
            hasTask && turn.IsNewTurn
                ? Use(Call("swarm_create_task", ("content", "Unclaimed work")), Finish("Partial output"))
                : Say("Idle"))).Build(Limits);

        var result = await swarm.RunAsync("No runnable work", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(SwarmRunStatus.Blocked, result.Status);
        Assert.Equal(1, Assert.Single(result.Agents).Turns);
        Assert.Null(result.Output);
        if (hasTask)
        {
            Assert.Equal(SwarmTaskState.Open, Assert.Single(result.Tasks).State);
        }
    }

    [Fact]
    public async Task RejectsFinalOutputWhileTasksAreOutstandingAndKeepsTheAcceptedOutput()
    {
        var events = new List<SwarmEvent>();
        var swarm = SwarmBuilder.Create().WithCoordinator(ScriptedChatClient.Agent("Coordinator", turn => turn.IsNewTurn
            ? Use(Finish("first"), Call("swarm_create_task", ("content", "Late work")), Finish("second"))
            : Say("Waiting"))).Build(Limits);

        var result = await swarm.RunAsync("Finish too early", events.Add, TestContext.Current.CancellationToken);

        Assert.Equal(SwarmRunStatus.Blocked, result.Status);
        Assert.Equal("first", result.Output);
        Assert.Equal("first", Assert.Single(result.Messages, message => message.Type == SwarmMessageType.FinalOutput).Content);
        Assert.Equal(SwarmTaskState.Open, Assert.Single(result.Tasks).State);
        var finishes = events.Where(evt => evt.ToolName == "swarm_finish").ToArray();
        Assert.Equal([true, false], finishes.Select(evt => evt.ToolSucceeded));
        Assert.Contains("1 task(s) are still open or assigned", finishes[1].Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DoesNotWakeTheCoordinatorForTaskNoticesResolvedBeforeItsFinalOutput(bool alsoSendsArtifact)
    {
        var workDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SwarmMessage[]? laterInput = null;
        var swarm = SwarmBuilder.Create()
            .WithCoordinator(ScriptedChatClient.Agent("Coordinator", async (turn, token) =>
            {
                if (turn.IsNewTurn)
                {
                    if (turn.Input.Messages.Any(message => message.Type == SwarmMessageType.Objective))
                    {
                        return Use(Call("swarm_create_task", ("content", "Work"), ("assignee", "worker")));
                    }

                    laterInput = [.. turn.Input.Messages];
                    return Say("Read the artifact");
                }

                if (turn.Result("swarm_finish") is not null)
                {
                    return Say("Done");
                }

                // The worker's completion notice arrives while this turn is still running.
                await workDone.Task.WaitAsync(token);
                return Use(Finish("done"));
            }))
            .AddAgent("worker", ScriptedChatClient.Agent("Worker", turn =>
            {
                if (turn.Result("swarm_complete_task") is not null)
                {
                    workDone.TrySetResult();
                    return Say("Done");
                }

                var taskId = Assert.Single(turn.Input.Messages).TaskId;
                var complete = Call("swarm_complete_task", ("taskId", taskId), ("result", "ok"));
                var artifact = Call("swarm_publish", ("content", "Extra notes"), ("kind", "Artifact"),
                    ("recipients", new[] { "coordinator" }), ("taskId", taskId));
                return alsoSendsArtifact ? Use(artifact, complete) : Use(complete);
            }))
            .Build(Limits);

        var result = await swarm.RunAsync("Finish once", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(SwarmRunStatus.Completed, result.Status);
        Assert.Equal("done", result.Output);
        // Only the resolved TaskCompleted notice is dropped; a task-linked Artifact still wakes the coordinator.
        Assert.Equal(alsoSendsArtifact ? 2 : 1, Assert.Single(result.Agents, agent => agent.Name == "coordinator").Turns);
        if (alsoSendsArtifact)
        {
            Assert.Equal(SwarmMessageType.Artifact, Assert.Single(laterInput!).Type);
        }
    }

    [Fact]
    public async Task ConcurrentRunsKeepSeparateBlackboardsAndSessions()
    {
        var histories = new ConcurrentDictionary<string, string[]>();
        var bothStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runCount = 0;
        var swarm = SwarmBuilder.Create().WithCoordinator(ScriptedChatClient.Agent("Coordinator", async (turn, token) =>
        {
            if (!turn.IsNewTurn)
            {
                return Say("Done");
            }

            var input = turn.Input;
            if (input.Messages.Any(message => message.Type == SwarmMessageType.Objective))
            {
                if (Interlocked.Increment(ref runCount) == 2)
                {
                    bothStarted.TrySetResult();
                }
                await bothStarted.Task.WaitAsync(token);
                return Use(Publish("Finding", input.Objective, "coordinator"));
            }

            histories[input.Objective] = turn.History.Where(message => message.Role == ChatRole.User)
                .Select(message => message.Text).ToArray();
            return Use(Finish(Assert.Single(input.Messages).Content));
        })).Build(Limits with { MaxTurns = 2 });

        var ct = TestContext.Current.CancellationToken;
        var results = await Task.WhenAll(swarm.RunAsync("run-alpha", cancellationToken: ct),
            swarm.RunAsync("run-beta", cancellationToken: ct));

        Assert.NotEqual(results[0].RunId, results[1].RunId);
        Assert.All(results, result =>
        {
            Assert.Equal(SwarmRunStatus.Completed, result.Status);
            Assert.Equal(2, Assert.Single(result.Agents).Turns);
            Assert.Equal(1, result.Messages[0].SequenceNumber);
            Assert.All(result.Messages, message => Assert.Equal(result.Output, message.Content));
            Assert.Equal(2, histories[result.Output!].Length);
        });
        Assert.All(histories["run-alpha"], prompt => Assert.DoesNotContain("run-beta", prompt));
        Assert.All(histories["run-beta"], prompt => Assert.DoesNotContain("run-alpha", prompt));
    }
}
