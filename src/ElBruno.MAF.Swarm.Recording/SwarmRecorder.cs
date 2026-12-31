using System.Collections.Immutable;
using System.Diagnostics;
using ElBruno.MAF.Swarm;

namespace ElBruno.MAF.Swarm.Recording;

public sealed class SwarmRecorder
{
    private readonly SwarmRecordingOptions _options;

    public SwarmRecorder(SwarmRecordingOptions? options = null)
    {
        _options = options ?? new SwarmRecordingOptions();
    }

    public SwarmRecordingMode Mode => _options.Mode;

    public SwarmRecordingSession Begin(string? objective = null)
        => new(Guid.NewGuid(), _options, objective);
}

public sealed class SwarmRecordingSession
{
    private readonly object _gate = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly SwarmRecordingOptions _options;
    private readonly string? _objective;
    private readonly Guid _recordingId;
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    private readonly List<SwarmRecordedEvent> _events = [];
    private readonly Dictionary<string, SwarmRecordedAgent> _agents =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, SwarmRecordedMessage> _messages = [];
    private readonly Dictionary<Guid, SwarmRecordedTask> _tasks = [];
    private readonly Dictionary<string, int> _turns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _toolCalls = new(StringComparer.OrdinalIgnoreCase);
    private Guid? _runId;
    private SwarmRunStatus? _status;
    private DateTimeOffset? _completedAt;
    private TimeSpan _duration;
    private string? _finalOutput;
    private string? _failure;
    private SwarmRecordingMetrics _metrics = UnknownMetrics();
    private bool _completed;

    internal SwarmRecordingSession(Guid recordingId, SwarmRecordingOptions options, string? objective)
    {
        _recordingId = recordingId;
        _options = options;
        _objective = options.Mode == SwarmRecordingMode.IncludeContent ? objective : null;
    }

    public Guid RecordingId => _recordingId;

    public Action<SwarmEvent> Observe => ObserveEvent;

    public void ObserveEvent(SwarmEvent executionEvent)
    {
        ArgumentNullException.ThrowIfNull(executionEvent);

        if (_options.Mode == SwarmRecordingMode.Disabled)
        {
            return;
        }

        lock (_gate)
        {
            if (_completed)
            {
                return;
            }

            _runId ??= executionEvent.RunId;
            _turns.TryGetValue(executionEvent.AgentName ?? string.Empty, out var turnCount);
            if (executionEvent.Turn is { } turn)
            {
                _turns[executionEvent.AgentName ?? string.Empty] = Math.Max(turnCount, turn);
            }

            if (executionEvent.ToolName is not null)
            {
                _toolCalls.TryGetValue(executionEvent.AgentName ?? string.Empty, out var toolCount);
                _toolCalls[executionEvent.AgentName ?? string.Empty] = toolCount + 1;
            }

            if (executionEvent.AgentName is not null)
            {
                var role = _agents.TryGetValue(executionEvent.AgentName, out var existing)
                    ? existing.Role
                    : null;
                var state = executionEvent.AgentState
                    ?? existing?.FinalState
                    ?? SwarmAgentState.Created;
                var output = _options.Mode == SwarmRecordingMode.IncludeContent
                    ? executionEvent.Output ?? existing?.FinalOutput
                    : null;
                var error = existing?.Error;
                var turns = executionEvent.Turn is { } observedTurn
                    ? observedTurn
                    : _turns.GetValueOrDefault(executionEvent.AgentName);
                _agents[executionEvent.AgentName] = new(
                    executionEvent.AgentName,
                    role,
                    state,
                    turns,
                    output,
                    error);
            }

            if (executionEvent.Message is { } message)
            {
                var recordedMessage = new SwarmRecordedMessage(
                    message.Id,
                    message.RunId,
                    message.SequenceNumber,
                    message.Timestamp,
                    message.Sender,
                    message.Recipients,
                    message.Type,
                    _options.Mode == SwarmRecordingMode.IncludeContent ? message.Content : null,
                    message.ReplyTo,
                    message.TaskId);
                _messages[message.Id] = recordedMessage;
            }

            if (executionEvent.Task is { } task)
            {
                var recordedTask = new SwarmRecordedTask(
                    task.Id,
                    _options.Mode == SwarmRecordingMode.IncludeContent ? task.Content : null,
                    task.Creator,
                    task.Owner,
                    task.State);
                _tasks[task.Id] = recordedTask;
            }

            var elapsed = _clock.Elapsed;
            var previous = _events.Count == 0
                ? TimeSpan.Zero
                : _events[^1].RelativeElapsed;
            if (elapsed < previous)
            {
                elapsed = previous;
            }

            _events.Add(new SwarmRecordedEvent(
                executionEvent.SequenceNumber,
                executionEvent.Kind.ToString(),
                elapsed,
                executionEvent.Timestamp,
                executionEvent.AgentName,
                executionEvent.AgentState,
                executionEvent.Turn,
                executionEvent.Message?.Id,
                executionEvent.Task?.Id,
                executionEvent.ToolName,
                executionEvent.ToolSucceeded,
                _options.Mode == SwarmRecordingMode.IncludeContent ? executionEvent.Output : null,
                null,
                executionEvent.Status,
                executionEvent.Task is { } eventRecordedTask && _options.Mode == SwarmRecordingMode.IncludeContent
                    ? eventRecordedTask.Content
                    : null,
                executionEvent.Task?.Creator,
                executionEvent.Task?.Owner,
                executionEvent.Task?.State));
        }
    }

    public void Complete(SwarmResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        lock (_gate)
        {
            if (_completed)
            {
                return;
            }

            _completed = true;
            _runId = result.RunId;
            _status = result.Status;
            _completedAt = DateTimeOffset.UtcNow;
            _duration = result.Elapsed;
            _finalOutput = _options.Mode == SwarmRecordingMode.IncludeContent ? result.Output : null;
            _failure = result.Status is SwarmRunStatus.Failed or SwarmRunStatus.TimedOut
                ? "The swarm execution failed or timed out."
                : null;

            foreach (var agent in result.Agents)
            {
                var output = _options.Mode == SwarmRecordingMode.IncludeContent ? agent.LastOutput : null;
                var error = _options.Mode == SwarmRecordingMode.IncludeContent
                    ? (agent.Error is null ? null : "An agent reported a failure.")
                    : null;
                _agents[agent.Name] = new(
                    agent.Name,
                    _agents.TryGetValue(agent.Name, out var existing) ? existing.Role : null,
                    agent.State,
                    agent.Turns,
                    output,
                    error);
            }

            foreach (var task in result.Tasks)
            {
                _tasks[task.Id] = new(
                    task.Id,
                    _options.Mode == SwarmRecordingMode.IncludeContent ? task.Content : null,
                    task.Creator,
                    task.Owner,
                    task.State);
            }

            foreach (var message in result.Messages)
            {
                _messages[message.Id] = new(
                    message.Id,
                    message.RunId,
                    message.SequenceNumber,
                    message.Timestamp,
                    message.Sender,
                    message.Recipients,
                    message.Type,
                    _options.Mode == SwarmRecordingMode.IncludeContent ? message.Content : null,
                    message.ReplyTo,
                    message.TaskId);
            }

            var usage = result.ReportedUsage;
            _metrics = usage is null
                ? UnknownMetrics()
                : new(
                    usage.InputTokenCount,
                    usage.OutputTokenCount,
                    usage.TotalTokenCount,
                    usage.CachedInputTokenCount,
                    usage.InputTokenCount is null &&
                    usage.OutputTokenCount is null &&
                    usage.TotalTokenCount is null,
                    [.. result.Agents.Select(agent =>
                        new SwarmRecordedAgentMetrics(
                            agent.Name,
                            agent.Turns,
                            null,
                            null,
                            null,
                            null,
                            null))]);
        }
    }

    public void Cancel(TimeSpan elapsed)
        => CompleteStatus(SwarmRunStatus.Cancelled, elapsed);

    public void Fail(TimeSpan elapsed)
        => CompleteStatus(SwarmRunStatus.Failed, elapsed);

    public SwarmRecording Snapshot()
    {
        lock (_gate)
        {
            var orderedEvents = _events
                .OrderBy(item => item.SequenceNumber)
                .ThenBy(item => item.Timestamp)
                .ToArray();

            TimeSpan previous = TimeSpan.Zero;
            var normalizedEvents = orderedEvents.Select(item =>
            {
                var elapsed = item.RelativeElapsed < previous ? previous : item.RelativeElapsed;
                previous = elapsed;
                return item with { RelativeElapsed = elapsed };
            }).ToImmutableArray();

            var agents = _agents.Values
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToImmutableArray();
            var messages = _messages.Values
                .OrderBy(item => item.SequenceNumber)
                .ToImmutableArray();
            var tasks = _tasks.Values
                .OrderBy(item => item.Id)
                .ToImmutableArray();
            var turnCount = agents.Sum(item => item.Turns);

            var summary = new SwarmRecordingSummary(
                agents.Length,
                normalizedEvents.Length,
                messages.Length,
                tasks.Length,
                tasks.Count(item => item.State == SwarmTaskState.Completed),
                turnCount,
                null,
                normalizedEvents.Count(item => item.EventKind == nameof(SwarmEventKind.ToolCompleted)));

            var timelineDuration = _duration;
            if (normalizedEvents.Length > 0 &&
                normalizedEvents[^1].RelativeElapsed > timelineDuration)
            {
                timelineDuration = normalizedEvents[^1].RelativeElapsed;
            }

            return new(
                new(
                    _recordingId,
                    _runId,
                    1,
                    _startedAt,
                    _completedAt,
                    _duration,
                    _status)
                {
                    TimelineDuration = timelineDuration
                },
                _options.Mode,
                agents,
                normalizedEvents,
                messages,
                tasks,
                _objective,
                _finalOutput,
                _failure,
                _metrics,
                summary);
        }
    }

    private void CompleteStatus(SwarmRunStatus status, TimeSpan elapsed)
    {
        lock (_gate)
        {
            if (_completed)
            {
                return;
            }

            _completed = true;
            _status = status;
            _completedAt = DateTimeOffset.UtcNow;
            _duration = elapsed;
            _failure = status is SwarmRunStatus.Failed or SwarmRunStatus.TimedOut
                ? "The swarm execution failed or timed out."
                : null;
        }
    }

    private static SwarmRecordingMetrics UnknownMetrics()
        => new(null, null, null, null, true, []);
}
