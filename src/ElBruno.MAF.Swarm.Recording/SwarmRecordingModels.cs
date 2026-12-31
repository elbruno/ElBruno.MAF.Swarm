using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using ElBruno.MAF.Swarm;

namespace ElBruno.MAF.Swarm.Recording;

public enum SwarmRecordingMode
{
    Disabled,
    MetadataOnly,
    IncludeContent
}

public sealed record SwarmRecordingOptions
{
    public SwarmRecordingMode Mode { get; init; } = SwarmRecordingMode.Disabled;
}

public sealed record SwarmRecordingMetadata(
    Guid RecordingId,
    Guid? RunId,
    int SchemaVersion,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt,
    TimeSpan Duration,
    SwarmRunStatus? Status)
{
    public TimeSpan TimelineDuration { get; init; }
}

public sealed record SwarmRecordedAgent(
    string Name,
    string? Role,
    SwarmAgentState FinalState,
    int Turns,
    string? FinalOutput,
    string? Error);

public sealed record SwarmRecordedTask(
    Guid Id,
    string? Content,
    string? Creator,
    string? Owner,
    SwarmTaskState State);

public sealed record SwarmRecordedMessage(
    Guid Id,
    Guid RunId,
    long SequenceNumber,
    DateTimeOffset Timestamp,
    string? Sender,
    ImmutableArray<string> Recipients,
    SwarmMessageType Type,
    string? Content,
    Guid? ReplyTo,
    Guid? TaskId);

public sealed record SwarmRecordedEvent(
    long SequenceNumber,
    string EventKind,
    TimeSpan RelativeElapsed,
    DateTimeOffset? Timestamp,
    string? AgentName,
    SwarmAgentState? AgentState,
    int? Turn,
    Guid? MessageId,
    Guid? TaskId,
    string? ToolName,
    bool? ToolSucceeded,
    string? Output,
    string? Error,
    SwarmRunStatus? Status,
    string? TaskContent = null,
    string? TaskCreator = null,
    string? TaskOwner = null,
    SwarmTaskState? TaskState = null);

public sealed record SwarmRecordingMetrics(
    long? InputTokenCount,
    long? OutputTokenCount,
    long? TotalTokenCount,
    long? CachedInputTokenCount,
    bool UsageUnknown,
    ImmutableArray<SwarmRecordedAgentMetrics> PerAgent);

public sealed record SwarmRecordedAgentMetrics(
    string AgentName,
    int Turns,
    int? ModelCalls,
    long? InputTokenCount,
    long? OutputTokenCount,
    long? TotalTokenCount,
    long? CachedInputTokenCount);

public sealed record SwarmRecordingSummary(
    int AgentCount,
    int EventCount,
    int MessageCount,
    int TaskCount,
    int CompletedTaskCount,
    int TurnCount,
    int? ModelCallCount,
    int ToolCallCount);

public sealed record SwarmRecording(
    SwarmRecordingMetadata Metadata,
    SwarmRecordingMode Mode,
    ImmutableArray<SwarmRecordedAgent> Agents,
    ImmutableArray<SwarmRecordedEvent> Events,
    ImmutableArray<SwarmRecordedMessage> Messages,
    ImmutableArray<SwarmRecordedTask> Tasks,
    string? Objective,
    string? FinalOutput,
    string? Failure,
    SwarmRecordingMetrics Metrics,
    SwarmRecordingSummary Summary)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static SwarmRecording FromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        SwarmRecording? recording;
        try
        {
            recording = JsonSerializer.Deserialize<SwarmRecording>(json, JsonOptions);
        }
        catch (JsonException error)
        {
            throw new SwarmRecordingValidationException("The recording JSON is malformed.", error);
        }

        if (recording is null)
        {
            throw new SwarmRecordingValidationException("The recording JSON could not be deserialized.");
        }

        return SwarmRecordingValidator.Validate(recording);
    }

    public SwarmRecording Validate()
        => SwarmRecordingValidator.Validate(this);
}
