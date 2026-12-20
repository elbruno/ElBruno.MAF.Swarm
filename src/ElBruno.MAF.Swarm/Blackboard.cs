using System.Collections.Immutable;

namespace ElBruno.MAF.Swarm;

internal sealed class Blackboard(
    Guid runId,
    Dictionary<string, string> participants,
    Action<SwarmMessage, SwarmTask?> notify,
    CancellationToken cancellationToken)
{
    internal const string SystemSender = "swarm";

    private readonly object _gate = new();
    private readonly List<SwarmMessage> _messages = [];
    private readonly Dictionary<Guid, SwarmTask> _tasks = [];
    private bool _closed;
    private string? _output;

    public void Start(string coordinator, string objective)
    {
        lock (_gate)
        {
            EnsureOpen();
            Append(SystemSender, [coordinator], SwarmMessageType.Objective, objective);
        }
    }

    public Guid Publish(string sender, string content, string kind, string[]? recipients, Guid? replyTo, Guid? taskId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        if (!Enum.TryParse<SwarmMessageType>(kind, ignoreCase: true, out var type) ||
            type is not (SwarmMessageType.Question or SwarmMessageType.Answer or SwarmMessageType.Progress or
                SwarmMessageType.Finding or SwarmMessageType.Decision or SwarmMessageType.Artifact or
                SwarmMessageType.Review or SwarmMessageType.Blocked or SwarmMessageType.Completed or SwarmMessageType.Error))
        {
            throw new ArgumentException("Choose a public message type such as Question, Answer or Finding.", nameof(kind));
        }

        var targets = recipients is null ? [] : recipients.Select(Resolve).Distinct().ToImmutableArray();
        lock (_gate)
        {
            EnsureOpen();
            if (replyTo is Guid replyId && !_messages.Any(message => message.Id == replyId))
            {
                throw new ArgumentException("The reply must reference a message in this run.", nameof(replyTo));
            }

            if (taskId is Guid id && !_tasks.ContainsKey(id))
            {
                throw new ArgumentException("The task must belong to this run.", nameof(taskId));
            }

            return Append(sender, targets, type, content, replyTo, taskId).Id;
        }
    }

    public Guid CreateTask(string creator, string content, string? assignee)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        var owner = assignee is null ? null : Resolve(assignee);
        var task = new SwarmTask(Guid.NewGuid(), content, creator, owner,
            owner is null ? SwarmTaskState.Open : SwarmTaskState.Assigned);

        lock (_gate)
        {
            EnsureOpen();
            _tasks.Add(task.Id, task);
            Append(creator, owner is null ? [] : [owner],
                owner is null ? SwarmMessageType.TaskOpened : SwarmMessageType.Assignment,
                content, taskId: task.Id, task: task);
            return task.Id;
        }
    }

    public bool ClaimTask(string agent, Guid taskId)
    {
        lock (_gate)
        {
            EnsureOpen();
            if (!_tasks.TryGetValue(taskId, out var task) || task.State != SwarmTaskState.Open)
            {
                return false;
            }

            task = task with { Owner = agent, State = SwarmTaskState.Assigned };
            _tasks[taskId] = task;
            Append(agent, [task.Creator], SwarmMessageType.TaskClaimed, task.Content, taskId: taskId, task: task);
            return true;
        }
    }

    public bool CompleteTask(string agent, Guid taskId, string result)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(result);
        lock (_gate)
        {
            EnsureOpen();
            if (!_tasks.TryGetValue(taskId, out var task) || task.State != SwarmTaskState.Assigned || task.Owner != agent)
            {
                return false;
            }

            task = task with { State = SwarmTaskState.Completed };
            _tasks[taskId] = task;
            Append(agent, [task.Creator], SwarmMessageType.TaskCompleted, result, taskId: taskId, task: task);
            return true;
        }
    }

    // Returns null when accepted, or the reason for rejection. A rejection keeps any previously accepted output.
    public string? SetOutput(string coordinator, string output)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(output);
        lock (_gate)
        {
            EnsureOpen();
            var outstanding = _tasks.Values.Count(task => task.State != SwarmTaskState.Completed);
            if (outstanding > 0)
            {
                return $"Final output rejected: {outstanding} task(s) are still open or assigned. " +
                    "End your turn and call swarm_finish again after every task is completed.";
            }

            _output = output;
            Append(coordinator, [], SwarmMessageType.FinalOutput, output);
            return null;
        }
    }

    public SwarmMessage[] ReadMessages(long afterSequence, string? relevantTo)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(afterSequence);
        lock (_gate)
        {
            return _messages.Skip((int)Math.Min(afterSequence, _messages.Count))
                .Where(message => relevantTo is null || IsRelevantTo(message, relevantTo))
                .Take(50).ToArray();
        }
    }

    public SwarmTask[] ReadOwnedTasks(string agent)
    {
        lock (_gate)
        {
            return _tasks.Values.Where(task => task.Owner == agent && task.State == SwarmTaskState.Assigned).ToArray();
        }
    }

    public bool IsTaskOpen(Guid taskId)
    {
        lock (_gate)
        {
            return _tasks.TryGetValue(taskId, out var task) && task.State == SwarmTaskState.Open;
        }
    }

    public static bool IsRelevantTo(SwarmMessage message, string agent) => message.Recipients.IsEmpty
        ? message.Sender != agent
        : message.Recipients.Contains(agent) &&
            (message.Sender != agent || message.Type is not (SwarmMessageType.TaskClaimed or SwarmMessageType.TaskCompleted));

    public (ImmutableArray<SwarmMessage> Messages, ImmutableArray<SwarmTask> Tasks, string? Output) Close()
    {
        lock (_gate)
        {
            _closed = true;
            return ([.. _messages], [.. _tasks.Values], _output);
        }
    }

    private SwarmMessage Append(string sender, ImmutableArray<string> recipients, SwarmMessageType type,
        string content, Guid? replyTo = null, Guid? taskId = null, SwarmTask? task = null)
    {
        var message = new SwarmMessage(Guid.NewGuid(), runId, _messages.Count + 1L, DateTimeOffset.UtcNow,
            sender, recipients, type, content, replyTo, taskId);
        _messages.Add(message);
        notify(message, task);
        return message;
    }

    private string Resolve(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return participants.TryGetValue(name, out var canonical)
            ? canonical
            : throw new ArgumentException($"'{name}' is not a participant in this run.", nameof(name));
    }

    private void EnsureOpen()
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_closed)
        {
            throw new InvalidOperationException("The Blackboard is closed.");
        }
    }
}
