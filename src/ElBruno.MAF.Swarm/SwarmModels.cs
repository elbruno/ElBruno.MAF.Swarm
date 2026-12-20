using System.Collections.Immutable;
using Microsoft.Extensions.AI;

namespace ElBruno.MAF.Swarm;

public enum SwarmMessageType
{
    Objective, Assignment, TaskOpened, TaskClaimed, TaskCompleted,
    Question, Answer, Progress, Finding, Decision, Artifact, Review, Blocked, Completed, Error, FinalOutput
}

public sealed record SwarmMessage(
    Guid Id,
    Guid RunId,
    long SequenceNumber,
    DateTimeOffset Timestamp,
    string Sender,
    ImmutableArray<string> Recipients,
    SwarmMessageType Type,
    string Content,
    Guid? ReplyTo = null,
    Guid? TaskId = null);

public enum SwarmTaskState { Open, Assigned, Completed }

public sealed record SwarmTask(Guid Id, string Content, string Creator, string? Owner, SwarmTaskState State);

public enum SwarmAgentState { Created, Ready, Running, Waiting, Completed, Failed, Cancelled }

public enum SwarmRunStatus { Completed, Blocked, Failed, Cancelled, TimedOut, TurnLimitReached }

public enum SwarmEventKind
{
    SwarmStarted, AgentRegistered, AgentStateChanged, AgentTurnCompleted, MessagePublished,
    TaskCreated, TaskAssigned, TaskClaimed, TaskCompleted, ToolCompleted, SwarmFinished
}

public sealed record SwarmEvent(
    Guid RunId,
    long SequenceNumber,
    DateTimeOffset Timestamp,
    SwarmEventKind Kind,
    string? AgentName = null,
    SwarmAgentState? AgentState = null,
    int? Turn = null,
    SwarmMessage? Message = null,
    SwarmTask? Task = null,
    string? ToolName = null,
    bool? ToolSucceeded = null,
    string? Output = null,
    string? Error = null,
    SwarmRunStatus? Status = null);

public sealed record SwarmAgentSummary(string Name, SwarmAgentState State, int Turns, string? LastOutput, string? Error);

public sealed record SwarmResult(
    Guid RunId,
    SwarmRunStatus Status,
    string? Output,
    ImmutableArray<SwarmAgentSummary> Agents,
    ImmutableArray<SwarmMessage> Messages,
    ImmutableArray<SwarmTask> Tasks,
    TimeSpan Elapsed,
    UsageDetails? ReportedUsage = null)
{
    public IEnumerable<string> Errors => Agents
        .Where(agent => agent.Error is not null)
        .Select(agent => $"{agent.Name}: {agent.Error}");
}
