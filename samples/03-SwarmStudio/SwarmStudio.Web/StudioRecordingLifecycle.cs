using ElBruno.MAF.Swarm;
using ElBruno.MAF.Swarm.Dashboard;
using ElBruno.MAF.Swarm.Recording;
using System.Diagnostics;

namespace SwarmStudio.Web;

public sealed class StudioRecordingLifecycle
{
    private readonly Lock _gate = new();
    private SwarmStudioRecordingMode _mode = SwarmStudioRecordingMode.Disabled;
    private SwarmRecordingSession? _active;
    private readonly Stopwatch _executionClock = new();
    private readonly StudioHistoryAccess _historyAccess;

    public StudioRecordingLifecycle(JsonSwarmRecordingStore? store = null, StudioHistoryAccess? historyAccess = null)
    {
        Store = store ?? new();
        _historyAccess = historyAccess ?? new StudioHistoryAccess();
    }

    public JsonSwarmRecordingStore Store { get; }

    public string? StatusMessage { get; private set; }
    public Guid? SavedRecordingId { get; private set; }
    public Task<IReadOnlyList<SwarmRecordingInfo>> ListRecordingsAsync(
        CancellationToken cancellationToken = default)
    {
        _historyAccess.EnsureAuthorized();
        return Store.ListAsync(cancellationToken);
    }
    public Task<SwarmRecording> LoadRecordingAsync(Guid recordingId,
        CancellationToken cancellationToken = default)
    {
        _historyAccess.EnsureAuthorized();
        return Store.LoadAsync(recordingId, cancellationToken);
    }
    public Task DeleteRecordingAsync(Guid recordingId,
        CancellationToken cancellationToken = default)
    {
        _historyAccess.EnsureAuthorized();
        return Store.DeleteAsync(recordingId, cancellationToken);
    }
    public SwarmStudioRecordingMode SelectedMode
    {
        get { lock (_gate) { return _mode; } }
    }
    public event Action? Changed;

    public void SetMode(SwarmStudioRecordingMode mode)
    {
        lock (_gate)
        {
            if (_active is null)
            {
                _mode = mode;
            }
        }
    }

    public async Task<SwarmResult> ExecuteAsync(
        Func<SwarmRunRequest, Task<SwarmResult>> run,
        SwarmRunRequest request)
    {
        SwarmRecordingSession? session = null;
        SwarmRecordingMode mode = SwarmRecordingMode.Disabled;
        var active = false;
        lock (_gate)
        {
            if (_active is not null)
            {
                active = true;
            }
            else
            {
                mode = MapMode(_mode);
                session = mode == SwarmRecordingMode.Disabled
                    ? null
                    : new SwarmRecorder(new() { Mode = mode }).Begin(request.Objective);
                _active = session;
                StatusMessage = null;
                SavedRecordingId = null;
            }
        }
        if (active)
        {
            return await run(request).ConfigureAwait(false);
        }
        Changed?.Invoke();
        _executionClock.Restart();

        var observedRequest = session is null
            ? request
            : request with
            {
                OnEvent = evt =>
                {
                    request.OnEvent(evt);
                    session.ObserveEvent(evt);
                }
            };

        SwarmResult result;
        try
        {
            result = await run(observedRequest).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            session?.Cancel(_executionClock.Elapsed);
            await PersistAsync(session, SwarmRunStatus.Cancelled).ConfigureAwait(false);
            throw;
        }
        catch (Exception)
        {
            session?.Fail(_executionClock.Elapsed);
            await PersistAsync(session, SwarmRunStatus.Failed).ConfigureAwait(false);
            throw;
        }
        finally
        {
            lock (_gate) { _active = null; }
        }

        session?.Complete(result);
        await PersistAsync(session, result.Status).ConfigureAwait(false);
        return result;
    }

    private async Task PersistAsync(SwarmRecordingSession? session, SwarmRunStatus status)
    {
        if (session is null)
        {
            return;
        }
        try
        {
            var snapshot = session.Snapshot();
            await Store.SaveAsync(snapshot, CancellationToken.None).ConfigureAwait(false);
            lock (_gate)
            {
                StatusMessage = "Recording saved";
                SavedRecordingId = snapshot.Metadata.RecordingId;
            }
        }
        catch (Exception)
        {
            lock (_gate)
            {
                StatusMessage = status switch
                {
                    SwarmRunStatus.Cancelled => "Execution was cancelled, but the recording could not be saved.",
                    SwarmRunStatus.Failed or SwarmRunStatus.TimedOut => "Execution failed, and the recording could not be saved.",
                    _ => "Execution completed, but the recording could not be saved."
                };
                SavedRecordingId = null;
            }
        }
        Changed?.Invoke();
    }

    private static SwarmRecordingMode MapMode(SwarmStudioRecordingMode mode) =>
        mode switch
        {
            SwarmStudioRecordingMode.MetadataOnly => SwarmRecordingMode.MetadataOnly,
            SwarmStudioRecordingMode.IncludeContent => SwarmRecordingMode.IncludeContent,
            _ => SwarmRecordingMode.Disabled
        };
}
