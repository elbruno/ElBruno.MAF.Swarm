using System.Net;
using System.Net.Http.Headers;
using System.Net.ServerSentEvents;
using System.Text.Json;
using ElBruno.MAF.Swarm.Dashboard;

namespace SwarmStudio.Monitoring;

internal sealed record Observation(string Connection, Guid? RunId = null, SwarmDashboardState? State = null,
    long Sequence = 0, DateTimeOffset? ObservedAt = null);

internal sealed class MonitorReader
{
    private int _generation;
    private bool _snapshot;
    public Observation Current { get; private set; } = new("Connecting");

    public static HttpClient Connect(Uri origin, string token)
    {
        if (!origin.IsLoopback || origin.Scheme != "https" || origin.PathAndQuery != "/" ||
            origin.Fragment.Length != 0 || origin.UserInfo.Length != 0 || token.Length < 32)
        {
            throw new InvalidOperationException("Configure a trusted local HTTPS monitor and a read credential.");
        }
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false })
        {
            BaseAddress = origin,
            Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = 4096
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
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
        if (frame.Version != 1 || frame.Application != MonitorContract.Application ||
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
                if (Current.RunId is null)
                {
                    using var runs = await client.GetAsync("monitor/runs", token);
                    runs.EnsureSuccessStatusCode();
                    if (runs.StatusCode == HttpStatusCode.NoContent)
                    {
                        await display(new("Connected, waiting for a run"));
                        await Task.Delay(1000, token);
                        continue;
                    }
                    var identity = await runs.Content.ReadFromJsonAsync<RunIdentity>(token);
                    if (identity?.Application != MonitorContract.Application || identity.RunId == Guid.Empty)
                    {
                        throw new InvalidDataException("Unexpected monitoring application.");
                    }
                    Current = Current with { RunId = identity.RunId };
                }

                var run = Current.RunId ?? throw new InvalidDataException("Missing run.");
                var generation = Begin(run);
                using var response = await client.GetAsync($"monitor/runs/{run}/events", HttpCompletionOption.ResponseHeadersRead, token);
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
                await display(new(e.StatusCode == HttpStatusCode.NotFound ? "Run unavailable" : "Access denied", Current.RunId));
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
