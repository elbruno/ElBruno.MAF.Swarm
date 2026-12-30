using ElBruno.MAF.Swarm;
using ElBruno.MAF.Swarm.Dashboard;
using ElBruno.MAF.Swarm.Recording;

namespace SwarmStudio.Web;

public sealed class StudioRecordingLifecycle
{
    private readonly Lock _gate = new();
    private SwarmStudioRecordingMode _mode = SwarmStudioRecordingMode.Disabled;
    private SwarmRecordingSession? _active;

    public StudioRecordingLifecycle(JsonSwarmRecordingStore? store = null)
    {
        Store = store ?? new();
    }

    public JsonSwarmRecordingStore Store { get; }

    public string? StatusMessage { get; private set; }
    public Guid? SavedRecordingId { get; private set; }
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
            session?.Cancel(TimeSpan.Zero);
            await PersistAsync(session).ConfigureAwait(false);
            throw;
        }
        catch (Exception)
        {
            session?.Fail(TimeSpan.Zero);
            await PersistAsync(session).ConfigureAwait(false);
            throw;
        }
        finally
        {
            lock (_gate) { _active = null; }
        }

        session?.Complete(result);
        await PersistAsync(session).ConfigureAwait(false);
        return result;
    }

    private async Task PersistAsync(SwarmRecordingSession? session)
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
                StatusMessage = "Execution completed, but the recording could not be saved.";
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
