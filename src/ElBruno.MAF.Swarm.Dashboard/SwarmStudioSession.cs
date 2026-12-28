namespace ElBruno.MAF.Swarm.Dashboard;

/// <summary>
/// Holds the active run for one user session (register it as a scoped service so each Blazor circuit gets its own).
/// Swarm events only swap an immutable snapshot; rendering happens later on the renderer's synchronization context.
/// </summary>
public sealed class SwarmStudioSession : IDisposable
{
    private readonly Lock _gate = new();
    private CancellationTokenSource? _stop;
    private int _generation;

    public SwarmDashboardState? State { get; private set; }

    /// <summary>Raised after every state change. Handlers must return quickly; Blazor components should call InvokeAsync.</summary>
    public event Action? Changed;

    /// <summary>Selects the scenario to display. An idle or finished session switches immediately; an active run is kept.</summary>
    public void Use(SwarmStudioScenario scenario)
    {
        lock (_gate)
        {
            if (ReferenceEquals(State?.Scenario, scenario) || State is { IsActive: true })
            {
                return;
            }

            _generation++;
            State = SwarmDashboardState.Create(scenario);
        }

        Changed?.Invoke();
    }

    /// <summary>Starts a new run with fresh state. Returns false when no scenario is selected or a run is already active.</summary>
    public bool Start(string? option = null) => Start(option, null, null);

    /// <summary>Starts a run with a submitted objective. A blank objective is rejected.</summary>
    internal bool Start(string? option, string? objective, SwarmProviderInfo? provider)
    {
        SwarmRunRequest request;
        SwarmStudioScenario scenario;
        int generation;
        lock (_gate)
        {
            if (State?.Scenario is null || State.IsActive || (objective is not null && string.IsNullOrWhiteSpace(objective)))
            {
                return false;
            }

            generation = ++_generation;
            _stop = new CancellationTokenSource();
            scenario = State.Scenario;
            State = SwarmDashboardState.Create(scenario) with
            {
                Phase = SwarmStudioPhase.Running,
                Option = option,
                SubmittedObjective = objective ?? scenario.Objective,
                Provider = provider,
                StartedAt = DateTimeOffset.UtcNow
            };
            request = new SwarmRunRequest(
                evt => Update(generation, state => evt.Kind == SwarmEventKind.SwarmFinished
                    ? state with { FinishedAt = evt.Timestamp }
                    : state.Apply(evt)),
                () => Update(generation, state => state with { ModelCalls = state.ModelCalls + 1 }),
                option,
                _stop.Token)
            {
                Objective = State.SubmittedObjective!,
                ReportTraceId = id => Update(generation, state => id == default || state.TraceId is not null
                    ? state : state with { TraceId = id }),
                ReportModelMetrics = (agent, metrics) => Update(generation, state => state.WithModelMetrics(agent, metrics))
            };
        }

        Changed?.Invoke();
        // Run away from the caller's synchronization context so the scheduler never waits for the UI.
        _ = Task.Run(() => RunAsync(scenario.RunAsync, request, generation));
        return true;
    }

    /// <summary>Requests cancellation. Messages stay available, and the runtime reports the final status.</summary>
    public void Stop()
    {
        CancellationTokenSource? stop;
        lock (_gate)
        {
            if (State is not { Phase: SwarmStudioPhase.Running })
            {
                return;
            }

            State = State with { Phase = SwarmStudioPhase.Stopping };
            stop = _stop;
        }

        Changed?.Invoke();
        stop?.Cancel();
    }

    /// <summary>Clears a finished run. Late events from that run are ignored afterwards.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            if (State?.Scenario is null || State.IsActive)
            {
                return;
            }

            _generation++;
            State = SwarmDashboardState.Create(State.Scenario);
        }

        Changed?.Invoke();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _generation++;
        }

        _stop?.Cancel();
    }

    private async Task RunAsync(Func<SwarmRunRequest, Task<SwarmResult>> run, SwarmRunRequest request, int generation)
    {
        try
        {
            var result = await run(request).ConfigureAwait(false);
            // The delegate still owns execution after its last event. Keep Start and Use gated until it returns.
            var error = result.Status == SwarmRunStatus.Failed ? string.Join("; ", result.Errors) : null;
            Update(generation, state => state.Finish(result.Status, string.IsNullOrEmpty(error) ? null : error, state.FinishedAt ?? DateTimeOffset.UtcNow)
                with
            { Output = result.Status == SwarmRunStatus.Completed ? result.Output : null });
        }
        catch (OperationCanceledException) when (request.CancellationToken.IsCancellationRequested)
        {
            Update(generation, state => state.Finish(SwarmRunStatus.Cancelled, null, DateTimeOffset.UtcNow) with { Output = null });
        }
        catch (Exception error)
        {
            Update(generation, state => state.Finish(SwarmRunStatus.Failed, error.Message, DateTimeOffset.UtcNow) with { Output = null });
        }
    }

    private void Update(int generation, Func<SwarmDashboardState, SwarmDashboardState> change)
    {
        lock (_gate)
        {
            if (generation != _generation || State is null || !State.IsActive)
            {
                return;
            }

            var updated = change(State);
            if (ReferenceEquals(updated, State))
            {
                return;
            }

            State = updated;
        }

        Changed?.Invoke();
    }
}
