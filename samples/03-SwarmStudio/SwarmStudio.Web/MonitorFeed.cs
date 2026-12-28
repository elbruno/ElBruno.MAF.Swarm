using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using ElBruno.MAF.Swarm;
using ElBruno.MAF.Swarm.Dashboard;

namespace SwarmStudio.Monitoring;

internal sealed class MonitorFeed(string? approvedObjectiveHash)
{
    private readonly Lock _gate = new();
    private readonly HashSet<Subscription> _subscribers = [];
    private SwarmDashboardState? _state;
    private long _sequence, _core;
    private bool _content;
    private int _characters;

    public async Task<SwarmResult> ObserveAsync(SwarmRunRequest request, IReadOnlyList<SwarmAgentProfile> profiles,
        Func<SwarmRunRequest, Task<SwarmResult>> execute)
    {
        Guid? run = null;
        void Publish(string kind, Update update)
        {
            lock (_gate)
            {
                if (run is not { } id || _state is not { IsActive: true } state || state.RunId != id)
                {
                    return;
                }

                if (update.Event is { } e)
                {
                    if (e.RunId != run || e.SequenceNumber <= _core)
                    {
                        return;
                    }
                    if (e.SequenceNumber != ++_core)
                    {
                        Evict();
                        return;
                    }

                    var message = e.Kind == SwarmEventKind.MessagePublished ? e.Message : null;
                    var task = e.Task;
                    if (e.AgentName is { } name && state.FindAgent(name) is null ||
                        message is not null && (message.RunId != run || message.Recipients.Length > 32 ||
                        !Known(message.Sender) || !message.Recipients.All(Known)) ||
                        task is not null && (!Known(task.Creator) || task.Owner is not null && !Known(task.Owner)))
                    {
                        Evict();
                        return;
                    }

                    update = new(Event: new(e.RunId, e.SequenceNumber, e.Timestamp, e.Kind, e.AgentName, e.AgentState,
                        e.Turn, message is null ? null : message with
                        {
                            Content = message.Type is SwarmMessageType.Error or SwarmMessageType.FinalOutput
                                ? "[withheld]" : Text(message.Content)
                        }, task is null ? null : task with { Content = Text(task.Content) }, ToolSucceeded: e.ToolSucceeded));
                }
                else if (update.Metrics is { } metrics)
                {
                    if (state.FindAgent(update.Agent) is null)
                    {
                        Evict();
                        return;
                    }
                    update = update with { Metrics = metrics with { LastError = null } };
                }
                else if (kind == "calls")
                {
                    update = new(Calls: state.ModelCalls + 1);
                }
                else if (kind == "terminal")
                {
                    update = update with
                    {
                        End = state.FinishedAt ?? DateTimeOffset.UtcNow,
                        Output = update.Status == SwarmRunStatus.Completed && update.Output is { } text ? AllowedText(text) : null
                    };
                }

                _state = update.Apply(kind, state);
                if (_state.Messages.Count > 256 || _state.Tasks.Length > 128 || _state.Activity.Count > 256 || _characters > 96_000)
                {
                    Evict();
                    return;
                }
                var frame = new Frame(1, MonitorContract.Application, id, ++_sequence, kind, update);
                foreach (var subscriber in _subscribers)
                {
                    if (!subscriber.Queue.Writer.TryWrite(frame))
                    {
                        subscriber.Disconnect();
                    }
                }

                bool Known(string id) => id == "swarm" || state.FindAgent(id) is not null;
            }
        }

        var observed = request with
        {
            OnEvent = e =>
            {
                if (e.Kind == SwarmEventKind.SwarmStarted && run is null)
                {
                    lock (_gate)
                    {
                        Evict();
                        run = e.RunId;
                        _sequence = _core = _characters = 0;
                        _content = approvedObjectiveHash is not null && request.Objective.Length <= 16000 &&
                            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Objective))) == approvedObjectiveHash;
                        if (_content)
                        {
                            approvedObjectiveHash = null;
                        }
                        if (profiles.Count is > 0 and <= 32 && profiles.All(p =>
                            p.Name.Length <= 64 && p.DisplayName.Length <= 128 && p.Role.Length <= 256))
                        {
                            _state = new()
                            {
                                RunId = run,
                                Phase = SwarmStudioPhase.Running,
                                SubmittedObjective = Text(request.Objective),
                                Agents = [.. profiles.Select(p => new SwarmAgentView(p with
                                {
                                    AvatarUrl = p.AvatarUrl is SwarmDashboardImages.CoordinatorBee or SwarmDashboardImages.ResearcherBee
                                        or SwarmDashboardImages.WriterBee or SwarmDashboardImages.ReviewerBee ? p.AvatarUrl : null
                                }, SwarmAgentState.Created, 0, 0, 0, null))]
                            };
                        }
                        Publish("event", new(Event: e));
                    }
                }
                else
                {
                    Publish("event", new(Event: e));
                }
                request.OnEvent(e);
            },
            OnModelCall = () => { Publish("calls", new()); request.OnModelCall(); },
            ReportModelMetrics = (name, metrics) =>
            {
                Publish("metrics", new(Agent: name, Metrics: metrics));
                request.ReportModelMetrics?.Invoke(name, metrics);
            }
        };
        using var stopping = request.CancellationToken.Register(() => Publish("stopping", new()));
        SwarmResult? result = null;
        try
        {
            result = await execute(observed);
            return result;
        }
        finally
        {
            var status = result?.RunId == run && result is not null ? result.Status :
                request.CancellationToken.IsCancellationRequested ? SwarmRunStatus.Cancelled : SwarmRunStatus.Failed;
            Publish("terminal", new(Status: status, Output: result?.Output));
        }
    }

    private string Text(string text) => AllowedText(text) ?? "[withheld]";

    private string? AllowedText(string text)
    {
        if (!_content || text.Length > 16000 || text.Contains("://", StringComparison.Ordinal) ||
            text.Contains("![", StringComparison.Ordinal) || text.Contains("Bearer ", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Authorization:", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("api-key", StringComparison.OrdinalIgnoreCase) || text.Contains(".azure.com", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        _characters += text.Length;
        return text;
    }

    private void Evict()
    {
        _state = null;
        foreach (var subscriber in _subscribers)
        {
            subscriber.Disconnect();
        }
    }

    internal sealed class Subscription(Frame first)
    {
        internal Frame First => first;
        internal readonly Channel<Frame> Queue = Channel.CreateBounded<Frame>(64);
        internal readonly CancellationTokenSource Lifetime = new(TimeSpan.FromMinutes(6));
        internal void Disconnect() => _ = Lifetime.CancelAsync();
    }

    internal Subscription? Subscribe(Guid id, out int status)
    {
        lock (_gate)
        {
            if (_state is not { RunId: { } current } state || current != id)
            {
                status = 404;
                return null;
            }
            if (_subscribers.Count >= 8)
            {
                status = 429;
                return null;
            }

            var sub = new Subscription(new(1, MonitorContract.Application, id, _sequence, "snapshot",
                new(Snapshot: Snapshot.From(state, _core))));
            _subscribers.Add(sub);
            status = 200;
            return sub;
        }
    }

    internal void Release(Subscription sub)
    {
        lock (_gate)
        {
            _subscribers.Remove(sub);
        }
        sub.Lifetime.Dispose();
    }

    public void Map(WebApplication app, string token)
    {
        if (token.Length < 32)
        {
            throw new InvalidOperationException("Monitoring requires a separate local credential.");
        }
        var group = app.MapGroup("/monitor/runs");
        group.AddEndpointFilter(async (context, next) =>
            MonitorContract.Authorized(context.HttpContext, "Bearer " + token) ? await next(context) : Results.Unauthorized());
        group.MapGet("/", () =>
        {
            lock (_gate)
            {
                return _state?.RunId is { } id ? Results.Ok(new RunIdentity(MonitorContract.Application, id)) : Results.NoContent();
            }
        });
        group.MapGet("/{id:guid}/events", StreamAsync);
    }

    private async Task StreamAsync(Guid id, HttpResponse response, CancellationToken aborted)
    {
        var sub = Subscribe(id, out var status);
        response.StatusCode = status;
        if (sub is null)
        {
            return;
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(sub.Lifetime.Token, aborted);
        var token = stop.Token;
        try
        {
            response.ContentType = "text/event-stream";
            await WriteAsync(sub.First);
            var pending = sub.Queue.Reader.ReadAsync(token).AsTask();
            while (true)
            {
                try
                {
                    var frame = await pending.WaitAsync(TimeSpan.FromSeconds(5), token);
                    await WriteAsync(frame);
                    pending = sub.Queue.Reader.ReadAsync(token).AsTask();
                }
                catch (TimeoutException)
                {
                    await response.WriteAsync("event: ping\ndata: {}\n\n", token);
                    await response.Body.FlushAsync(token);
                }
            }

            async Task WriteAsync(Frame frame)
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(frame, MonitorContract.Json);
                if (bytes.Length > MonitorContract.MaxBytes)
                {
                    throw new InvalidDataException("Monitoring frame exceeded the size limit.");
                }
                await response.WriteAsync($"id: {frame.Sequence}\ndata: ", token);
                await response.Body.WriteAsync(bytes, token);
                await response.WriteAsync("\n\n", token);
                await response.Body.FlushAsync(token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            Release(sub);
        }
    }
}
