using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using ElBruno.MAF.Swarm;
using ElBruno.MAF.Swarm.Dashboard;

namespace SwarmStudio.Monitoring;

internal sealed class MonitorFeed(string? approvedObjectiveHash, string application = MonitorContract.DefaultApplication)
{
    private readonly Lock _gate = new();
    private readonly List<Projection> _runs = [];
    private Guid? _unavailable;
    private int _streams;

    private sealed class Projection(Guid id, bool content)
    {
        internal readonly Guid Instance = Guid.NewGuid();
        internal readonly HashSet<Subscription> Subscribers = [];
        internal SwarmDashboardState State = new() { RunId = id, Phase = SwarmStudioPhase.Running };
        internal long Sequence, Core;
        private int _characters;

        internal RunSummary Summary => new(id, Instance, State.Phase, State.Status, State.StartedAt!.Value,
            State.IsActive ? null : State.FinishedAt, State.Agents.Length);

        internal string Text(string text) => AllowedText(text) ?? "[withheld]";

        internal string? AllowedText(string text)
        {
            if (!content || text.Length > 16000 || text.Contains("://", StringComparison.Ordinal) ||
                text.Contains("![", StringComparison.Ordinal) || text.Contains("Bearer ", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("Authorization:", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("api-key", StringComparison.OrdinalIgnoreCase) || text.Contains(".azure.com", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            _characters += text.Length;
            return text;
        }

        internal bool Oversized => State.Messages.Count > 256 || State.Tasks.Length > 128 ||
            State.Activity.Count > 256 || _characters > 96_000;
    }

    // Called under the same lock as the first event, so a listed projection always has a start time.
    private Projection? Start(Guid id, string objective, IReadOnlyList<SwarmAgentProfile> profiles, ActivityTraceId? trace)
    {
        var content = approvedObjectiveHash is not null && objective.Length <= 16000 &&
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(objective))) == approvedObjectiveHash;
        if (content)
        {
            approvedObjectiveHash = null;
        }
        _unavailable = id;
        if (id == Guid.Empty || _runs.Any(p => p.State.RunId == id) || profiles.Count is 0 or > 32 ||
            profiles.Any(p => p.Name.Length > 64 || p.DisplayName.Length > 128 || p.Role.Length > 256))
        {
            return null;
        }
        if (_runs.Count == MonitorContract.MaxRuns)
        {
            var oldest = _runs.Where(p => !p.State.IsActive).MinBy(p => p.State.FinishedAt);
            if (oldest is null)
            {
                return null;
            }
            Evict(oldest);
        }
        _unavailable = null;
        var projection = new Projection(id, content);
        projection.State = projection.State with
        {
            TraceId = trace,
            SubmittedObjective = projection.Text(objective),
            Agents = [.. profiles.Select(p => new SwarmAgentView(p with
            {
                AvatarUrl = p.AvatarUrl is SwarmDashboardImages.CoordinatorBee or SwarmDashboardImages.ResearcherBee
                    or SwarmDashboardImages.WriterBee or SwarmDashboardImages.ReviewerBee ? p.AvatarUrl : null
            }, SwarmAgentState.Created, 0, 0, 0, null))]
        };
        _runs.Insert(0, projection);
        return projection;
    }

    public async Task<SwarmResult> ObserveAsync(SwarmRunRequest request, IReadOnlyList<SwarmAgentProfile> profiles,
        Func<SwarmRunRequest, Task<SwarmResult>> execute)
    {
        Guid? run = null;
        Projection? projection = null;
        void Publish(string kind, Update update)
        {
            lock (_gate)
            {
                if (run is not { } id || projection is not { State.IsActive: true } p)
                {
                    return;
                }
                var state = p.State;

                if (update.Event is { } e)
                {
                    if (e.RunId != run || e.SequenceNumber <= p.Core)
                    {
                        return;
                    }
                    if (e.SequenceNumber != ++p.Core)
                    {
                        Reject();
                        return;
                    }

                    var message = e.Kind == SwarmEventKind.MessagePublished ? e.Message : null;
                    var task = e.Task;
                    if (e.AgentName is { } name && state.FindAgent(name) is null ||
                        message is not null && (message.RunId != run || message.Recipients.Length > 32 ||
                        !Known(message.Sender) || !message.Recipients.All(Known)) ||
                        task is not null && (!Known(task.Creator) || task.Owner is not null && !Known(task.Owner)))
                    {
                        Reject();
                        return;
                    }

                    update = new(Event: new(e.RunId, e.SequenceNumber, e.Timestamp, e.Kind, e.AgentName, e.AgentState,
                        e.Turn, message is null ? null : message with
                        {
                            Content = message.Type is SwarmMessageType.Error or SwarmMessageType.FinalOutput
                                ? "[withheld]" : p.Text(message.Content)
                        }, task is null ? null : task with { Content = p.Text(task.Content) }, ToolSucceeded: e.ToolSucceeded));
                }
                else if (update.Metrics is { } metrics)
                {
                    if (state.FindAgent(update.Agent) is null)
                    {
                        Reject();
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
                        Output = update.Status == SwarmRunStatus.Completed && update.Output is { } text ? p.AllowedText(text) : null
                    };
                }

                p.State = update.Apply(kind, state);
                if (p.Oversized)
                {
                    Reject();
                    return;
                }
                var frame = new Frame(1, application, id, ++p.Sequence, kind, update);
                foreach (var subscriber in p.Subscribers)
                {
                    if (!subscriber.Queue.Writer.TryWrite(frame))
                    {
                        subscriber.Disconnect();
                    }
                }

                bool Known(string id) => id == "swarm" || state.FindAgent(id) is not null;
                void Reject()
                {
                    Evict(p);
                    _unavailable = id;
                    projection = null;
                }
            }
        }

        var observed = request with
        {
            OnEvent = e =>
            {
                if (e.Kind == SwarmEventKind.SwarmStarted && run is null)
                {
                    // Core emits this event synchronously inside its tagged run activity.
                    ActivityTraceId? trace = Activity.Current is
                    { Source.Name: "ElBruno.MAF.Swarm", OperationName: "Swarm run", IdFormat: ActivityIdFormat.W3C } activity &&
                        activity.GetTagItem("swarm.run.id") as string == e.RunId.ToString() ? activity.TraceId : null;
                    lock (_gate)
                    {
                        run = e.RunId;
                        if (e.SequenceNumber == 1)
                        {
                            projection = Start(e.RunId, request.Objective, profiles, trace);
                        }
                        else
                        {
                            _unavailable = e.RunId;
                        }
                        Publish("event", new(Event: e));
                    }
                    if (trace is { } id)
                    {
                        request.ReportTraceId?.Invoke(id);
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

    private void Evict(Projection run)
    {
        _runs.Remove(run);
        foreach (var subscriber in run.Subscribers)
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

    internal Subscription? Subscribe(Guid id, out int status, Guid? instance = null)
    {
        lock (_gate)
        {
            var run = _runs.Find(p => p.State.RunId == id);
            if (run is null || instance.HasValue && run.Instance != instance)
            {
                status = 404;
                return null;
            }
            if (_streams >= 8)
            {
                status = 429;
                return null;
            }

            var sub = new Subscription(new(1, application, id, run.Sequence, "snapshot",
                new(Snapshot: Snapshot.From(run.State, run.Core))));
            run.Subscribers.Add(sub);
            _streams++;
            status = 200;
            return sub;
        }
    }

    internal void Release(Subscription sub)
    {
        lock (_gate)
        {
            _runs.Find(p => p.State.RunId == sub.First.RunId)?.Subscribers.Remove(sub);
            _streams--;
        }
        sub.Lifetime.Dispose();
    }

    public void Map(WebApplication app)
    {
        if (!MonitorContract.ValidId(application) || app.Configuration["Monitor:Token"] is not { Length: >= 32 })
        {
            throw new InvalidOperationException("Configure a monitoring application ID and separate local credential.");
        }
        var group = app.MapGroup("/monitor/runs");
        group.AddEndpointFilter(async (context, next) =>
        {
            var token = app.Configuration["Monitor:Token"];
            if (token is not { Length: >= 32 } || !MonitorContract.Authorized(context.HttpContext, "Bearer " + token))
            {
                return Results.Unauthorized();
            }
            context.HttpContext.Items[this] = token;
            return await next(context);
        });
        group.MapGet("/", (int? catalog, HttpResponse response) =>
        {
            lock (_gate)
            {
                if (catalog is null)
                {
                    return _runs.Count == 0 ? Results.NoContent() : Results.Ok(new RunIdentity(application, _runs[0].Summary.RunId));
                }
                if (catalog != 2)
                {
                    return Results.BadRequest();
                }
                response.Headers["X-Monitor-Application"] = application;
                return _runs.Count == 0 && _unavailable is null ? Results.NoContent() :
                    Results.Json(new RunCatalog(2, application, [.. _runs.Select(p => p.Summary)], _unavailable), MonitorContract.Json);
            }
        });
        group.MapGet("/{id:guid}/events", StreamAsync);
    }

    private async Task StreamAsync(Guid id, Guid? instance, HttpResponse response, IConfiguration configuration, CancellationToken aborted)
    {
        var sub = Subscribe(id, out var status, instance);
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
            if (!Authorized())
            {
                response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            await WriteAsync(sub.First);
            var pending = sub.Queue.Reader.ReadAsync(token).AsTask();
            while (Authorized())
            {
                try
                {
                    var frame = await pending.WaitAsync(TimeSpan.FromSeconds(5), token);
                    if (!Authorized())
                    {
                        break;
                    }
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
        bool Authorized() => Equals(response.HttpContext.Items[this], configuration["Monitor:Token"]);
    }
}
