using System.Collections.Immutable;

namespace ElBruno.MAF.Swarm.Dashboard;

public enum SwarmStudioPhase { Idle, Running, Stopping, Finished }

public sealed record SwarmAgentView(
    SwarmAgentProfile Profile,
    SwarmAgentState State,
    int Turns,
    int MessagesSent,
    int ToolCalls,
    string? Error)
{
    public string Name => Profile.Name;
    public SwarmModelMetrics? ModelMetrics { get; init; }
}

/// <summary>A period during which an agent was running a turn.</summary>
public sealed record SwarmActivitySpan(string Agent, int Turn, DateTimeOffset Start, DateTimeOffset? End);

/// <summary>
/// Immutable view of one run, rebuilt from genuine <see cref="SwarmEvent"/> values.
/// Components read a consistent snapshot while the scheduler keeps producing events on other threads.
/// </summary>
public sealed record SwarmDashboardState
{
    /// <summary>Local execution details. A read-only projection has no scenario or execution delegate.</summary>
    public SwarmStudioScenario? Scenario { get; init; }
    public SwarmStudioPhase Phase { get; init; }
    public Guid? RunId { get; init; }
    public System.Diagnostics.ActivityTraceId? TraceId { get; init; }
    public string? Option { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    public SwarmRunStatus? Status { get; init; }
    public string? Output { get; init; }
    public string? Error { get; init; }
    public ImmutableArray<SwarmAgentView> Agents { get; init; } = [];
    public ImmutableList<SwarmMessage> Messages { get; init; } = [];
    public ImmutableArray<SwarmTask> Tasks { get; init; } = [];
    public ImmutableList<SwarmActivitySpan> Activity { get; init; } = [];
    public int ToolInvocations { get; init; }
    public int FailedToolInvocations { get; init; }
    public int ModelCalls { get; init; }
    public int? HistoricalModelCalls { get; init; }
    public SwarmModelMetrics? HistoricalModelMetrics { get; init; }
    public string? SubmittedObjective { get; init; }
    /// <summary>The provider shown when the run started, if the host supplied one.</summary>
    public SwarmProviderInfo? Provider { get; init; }

    public SwarmDashboardState WithModelMetrics(string name, SwarmModelMetrics metrics) =>
        UpdateAgent(name, agent => agent with { ModelMetrics = metrics });

    internal SwarmModelMetrics AggregateModelMetrics()
    {
        var metrics = Agents.Select(agent => agent.ModelMetrics).OfType<SwarmModelMetrics>().ToArray();
        var cached = Sum(metrics.Select(item => item.CachedInputTokens));
        return new(metrics.Sum(item => item.Calls),
            Sum(metrics.Select(item => item.InputTokens)), Sum(metrics.Select(item => item.OutputTokens)),
            Sum(metrics.Select(item => item.TotalTokens)), TimeSpan.Zero, metrics.Any(item => item.UsageIncomplete))
        {
            CachedInputTokens = cached,
            CallsKnown = metrics.Length > 0 && metrics.All(item => item.CallsKnown),
            ModelTimeKnown = metrics.Length > 0 && metrics.All(item => item.ModelTimeKnown),
            // Agents that reported input but no cached count make the aggregate cached value partial.
            CachedInputIncomplete = cached is not null && metrics.Any(item =>
                item.CachedInputIncomplete || item is { InputTokens: not null, CachedInputTokens: null })
        };
    }

    private static long? Sum(IEnumerable<long?> values)
    {
        long? total = null;
        foreach (var value in values)
        {
            if (value is { } count)
            {
                total = total.GetValueOrDefault() + count;
            }
        }

        return total;
    }

    public static SwarmDashboardState Create(SwarmStudioScenario scenario) => new()
    {
        Scenario = scenario,
        Agents = [.. scenario.Agents.Select(profile => new SwarmAgentView(profile, SwarmAgentState.Created, 0, 0, 0, null))],
    };

    public bool IsActive => Phase is SwarmStudioPhase.Running or SwarmStudioPhase.Stopping;
    internal bool OutputWithheld => Scenario is null && Status == SwarmRunStatus.Completed && Output is null;
    public int RunningAgents => Agents.Count(agent => agent.State == SwarmAgentState.Running);
    public int TotalTurns => Agents.Sum(agent => agent.Turns);
    public int CompletedTasks => Tasks.Count(task => task.State == SwarmTaskState.Completed);

    public TimeSpan Elapsed(DateTimeOffset now) =>
        StartedAt is { } start ? (FinishedAt ?? now) - start : TimeSpan.Zero;

    public SwarmAgentView? FindAgent(string? name) =>
        name is null ? null : Agents.FirstOrDefault(agent => string.Equals(agent.Name, name, StringComparison.OrdinalIgnoreCase));

    public SwarmAgentProfile ProfileFor(string name) => FindAgent(name)?.Profile ?? new SwarmAgentProfile(name, Titleize(name), "Agent");

    public SwarmDashboardState Apply(SwarmEvent evt)
    {
        if (RunId is { } runId && evt.RunId != runId)
        {
            return this;
        }

        switch (evt.Kind)
        {
            case SwarmEventKind.SwarmStarted:
                return this with { RunId = evt.RunId, StartedAt = StartedAt ?? evt.Timestamp };
            case SwarmEventKind.AgentRegistered when evt.AgentName is { } name:
                return UpdateAgent(name, agent => agent with { State = evt.AgentState ?? agent.State });
            case SwarmEventKind.AgentStateChanged when evt is { AgentName: { } name, AgentState: { } state }:
                return UpdateAgent(name, agent => agent with
                {
                    State = state,
                    Turns = Math.Max(agent.Turns, evt.Turn ?? 0),
                    Error = state == SwarmAgentState.Failed ? evt.Error : agent.Error
                }).Track(name, state, evt.Turn ?? 0, evt.Timestamp);
            case SwarmEventKind.AgentTurnCompleted when evt.AgentName is { } name:
                return UpdateAgent(name, agent => agent with { Turns = Math.Max(agent.Turns, evt.Turn ?? 0) });
            case SwarmEventKind.MessagePublished when evt.Message is { } message:
                return AddMessage(message);
            case SwarmEventKind.TaskCreated or SwarmEventKind.TaskAssigned or SwarmEventKind.TaskClaimed or SwarmEventKind.TaskCompleted
                when evt.Task is { } task:
                var index = IndexOf(Tasks, existing => existing.Id == task.Id);
                return this with { Tasks = index < 0 ? Tasks.Add(task) : Tasks.SetItem(index, task) };
            case SwarmEventKind.ToolCompleted:
                var counted = this with
                {
                    ToolInvocations = ToolInvocations + 1,
                    FailedToolInvocations = FailedToolInvocations + (evt.ToolSucceeded == false ? 1 : 0)
                };
                return evt.AgentName is { } toolUser
                    ? counted.UpdateAgent(toolUser, agent => agent with { ToolCalls = agent.ToolCalls + 1 })
                    : counted;
            case SwarmEventKind.SwarmFinished:
                return this with
                {
                    Phase = SwarmStudioPhase.Finished,
                    Status = evt.Status,
                    Output = evt.Output,
                    FinishedAt = evt.Timestamp,
                    Activity = CloseActivity(evt.Timestamp)
                };
            default:
                return this;
        }
    }

    /// <summary>Records the outcome when the run ends without a SwarmFinished event, for example after an exception.</summary>
    public SwarmDashboardState Finish(SwarmRunStatus status, string? error, DateTimeOffset now) => Phase == SwarmStudioPhase.Finished
        ? this
        : this with
        {
            Phase = SwarmStudioPhase.Finished,
            Status = status,
            Error = error,
            FinishedAt = now,
            Activity = CloseActivity(now)
        };

    private SwarmDashboardState AddMessage(SwarmMessage message)
    {
        if (Messages.Any(existing => existing.Id == message.Id))
        {
            return this;
        }

        // Events arrive in order, but insert by sequence number so the board always matches the runtime order.
        var position = Messages.Count;
        while (position > 0 && Messages[position - 1].SequenceNumber > message.SequenceNumber)
        {
            position--;
        }

        var updated = this with { Messages = Messages.Insert(position, message) };
        return FindAgent(message.Sender) is null
            ? updated
            : updated.UpdateAgent(message.Sender, agent => agent with { MessagesSent = agent.MessagesSent + 1 });
    }

    private SwarmDashboardState UpdateAgent(string name, Func<SwarmAgentView, SwarmAgentView> update)
    {
        var index = IndexOf(Agents, agent => string.Equals(agent.Name, name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            return this with { Agents = Agents.SetItem(index, update(Agents[index])) };
        }

        var added = new SwarmAgentView(new SwarmAgentProfile(name, Titleize(name), "Agent"), SwarmAgentState.Created, 0, 0, 0, null);
        return this with { Agents = Agents.Add(update(added)) };
    }

    private SwarmDashboardState Track(string agent, SwarmAgentState state, int turn, DateTimeOffset at)
    {
        var open = Activity.FindLastIndex(span => span.End is null && string.Equals(span.Agent, agent, StringComparison.OrdinalIgnoreCase));
        if (state == SwarmAgentState.Running)
        {
            return open >= 0 ? this : this with { Activity = Activity.Add(new SwarmActivitySpan(agent, turn, at, null)) };
        }

        return open < 0 ? this : this with { Activity = Activity.SetItem(open, Activity[open] with { End = at }) };
    }

    private ImmutableList<SwarmActivitySpan> CloseActivity(DateTimeOffset at) =>
        [.. Activity.Select(span => span.End is null ? span with { End = at } : span)];

    private static int IndexOf<T>(ImmutableArray<T> items, Func<T, bool> match)
    {
        for (var index = 0; index < items.Length; index++)
        {
            if (match(items[index]))
            {
                return index;
            }
        }

        return -1;
    }

    private static string Titleize(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];
}
