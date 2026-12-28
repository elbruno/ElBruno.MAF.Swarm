using System.Net;
using System.Net.Http.Headers;
using System.Net.ServerSentEvents;
using System.Text.Json;
using ElBruno.MAF.Swarm.Dashboard;

namespace SwarmStudio.Monitoring;

internal sealed record Observation(string Connection, Guid? RunId = null, SwarmDashboardState? State = null,
    long Sequence = 0, DateTimeOffset? ObservedAt = null);

internal sealed record MonitorApplication(string Id, string DisplayName, HttpClient Client) : IDisposable
{
    public void Dispose() => Client.Dispose();
}

internal sealed class MonitorReader(string application = MonitorContract.DefaultApplication, RunSummary? selection = null)
{
    private int _generation;
    private bool _snapshot;
    public Observation Current { get; private set; } = new("Connecting");
    public RunCatalog? Catalog { get; private set; }
    public RunSummary? Selected { get; private set; } = selection;

    public static HttpClient Connect(Uri origin, string token)
    {
        if (origin.Host is not ("localhost" or "127.0.0.1" or "[::1]") || origin.Scheme != "https" ||
            origin.PathAndQuery != "/" || origin.Fragment.Length != 0 || origin.UserInfo.Length != 0 ||
            token.Length < 32 || token.Any(char.IsWhiteSpace))
        {
            throw new InvalidOperationException("Configure a trusted local HTTPS monitor and a read credential.");
        }
        // An abandoned SSE response never drains. Close it immediately to release the producer's slot.
        var client = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            MaxResponseDrainSize = 0
        })
        {
            BaseAddress = origin,
            Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = 4096
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        // A fresh catalog request must not reuse a connection involved in a cancelled stream switch.
        client.DefaultRequestHeaders.ConnectionClose = true;
        return client;
    }

    internal int Begin(Guid run)
    {
        if (run == Guid.Empty || Current.RunId is { } bound && bound != run)
        {
            throw new InvalidDataException("Unexpected monitoring run.");
        }
        Current = Current with { RunId = run };
        _snapshot = false;
        return ++_generation;
    }

    internal bool Accept(int generation, Frame frame)
    {
        if (generation != _generation)
        {
            return false;
        }
        if (frame.Version != 1 || frame.Application != application ||
            frame.RunId != Current.RunId || frame.Payload is null)
        {
            throw new InvalidDataException("Unexpected monitoring identity or version.");
        }
        SwarmDashboardState next;
        if (!_snapshot)
        {
            if (frame.Kind != "snapshot" || frame.Payload.Snapshot is not { } snapshot || frame.Sequence < Current.Sequence)
            {
                throw new InvalidDataException("Expected a fresh snapshot.");
            }
            next = snapshot.Restore(frame.RunId);
            _snapshot = true;
        }
        else
        {
            if (frame.Sequence <= Current.Sequence)
            {
                return false;
            }
            if (frame.Sequence != Current.Sequence + 1 || Current.State is not { IsActive: true } state)
            {
                throw new InvalidDataException("Monitoring sequence gap.");
            }
            next = frame.Payload.Apply(frame.Kind, state);
        }
        Current = new("Connected", frame.RunId, next, frame.Sequence, DateTimeOffset.UtcNow);
        return true;
    }

    // One loop per viewer. A reconnect stays pinned to the same run, even after producer restart.
    public async Task WatchAsync(HttpClient client, Func<Observation, Task> display, CancellationToken token)
    {
        var delay = 500;
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (Catalog is null)
                {
                    using var runs = await client.GetAsync("monitor/runs?catalog=2", token);
                    runs.EnsureSuccessStatusCode();
                    var catalog = runs.StatusCode == HttpStatusCode.NoContent
                        ? new RunCatalog(2, runs.Headers.TryGetValues("X-Monitor-Application", out var ids) ? string.Join(",", ids) : "", [])
                        : await runs.Content.ReadFromJsonAsync<RunCatalog>(MonitorContract.Json, token);
                    if (catalog is not { Version: 2, Runs.Length: <= MonitorContract.MaxRuns } ||
                        catalog.Application != application ||
                        catalog.Runs.Any(r => r is null || r.RunId == Guid.Empty || r.Instance == Guid.Empty ||
                            r.AgentCount is < 1 or > 32) ||
                        catalog.Runs.DistinctBy(r => r.RunId).Count() != catalog.Runs.Length ||
                        catalog.Runs.DistinctBy(r => r.Instance).Count() != catalog.Runs.Length)
                    {
                        await display(new("Invalid application catalog"));
                        return;
                    }
                    if (catalog.Runs.Length == 0 && Selected is null && catalog.Unavailable is null)
                    {
                        await display(new("Connected, waiting for a run"));
                        await Task.Delay(1000, token);
                        continue;
                    }
                    Catalog = catalog;
                    Selected ??= catalog.Runs.FirstOrDefault();
                    if (Selected is null || !catalog.Runs.Any(r => r.RunId == Selected.RunId && r.Instance == Selected.Instance))
                    {
                        await display(new("Run unavailable", Selected?.RunId));
                        return;
                    }
                    Current = Current with { RunId = Selected.RunId };
                    await display(Current);
                }

                var run = Current.RunId ?? throw new InvalidDataException("Missing run.");
                var generation = Begin(run);
                using var response = await client.GetAsync($"monitor/runs/{run}/events?instance={Selected!.Instance}",
                    HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentType?.MediaType != "text/event-stream")
                {
                    throw new InvalidDataException("Expected an event stream.");
                }
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                await using var stream = await response.Content.ReadAsStreamAsync(token);
                await foreach (var item in SseParser.Create(stream).EnumerateAsync(deadline.Token))
                {
                    deadline.CancelAfter(TimeSpan.FromSeconds(15));
                    if (item.EventType == "ping" && _snapshot)
                    {
                        continue;
                    }
                    if (item.Data.Length > MonitorContract.MaxBytes ||
                        JsonSerializer.Deserialize<Frame>(item.Data, MonitorContract.Json) is not { } frame)
                    {
                        throw new InvalidDataException("Invalid monitoring frame.");
                    }
                    if (Accept(generation, frame))
                    {
                        delay = 500;
                        await display(Current);
                    }
                }
            }
            catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            {
                var missing = e.StatusCode == HttpStatusCode.NotFound && Selected is not null && Catalog is not null;
                if (!missing)
                {
                    Catalog = null;
                }
                Current = new(missing ? "Run unavailable" :
                    e.StatusCode == HttpStatusCode.NotFound ? "Producer unavailable" : "Unauthorized", Selected?.RunId);
                await display(Current);
                return;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or JsonException ||
                e is OperationCanceledException && !token.IsCancellationRequested)
            {
                // Show the last consistent projection, never raw response or connection details.
            }
            token.ThrowIfCancellationRequested();
            await display(Current with { Connection = Current.State is null ? "Producer unavailable" : "Stale, reconnecting" });
            await Task.Delay(delay, token);
            delay = Math.Min(5000, delay * 2);
        }
    }
}
