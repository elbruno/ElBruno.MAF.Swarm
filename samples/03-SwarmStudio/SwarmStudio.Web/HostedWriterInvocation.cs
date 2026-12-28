using System.ClientModel.Primitives;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using FoundrySwarm;
using OpenAI.Responses;
using SwarmStudio.WorkerDefaults;

namespace SwarmStudio.Web;

// One caller instance belongs to one Swarm run and the Writer role. Deployment wiring is separate.
internal sealed class HostedWriterInvocation : IDisposable
{
    private readonly Uri _endpoint;
    private readonly TokenCredential _credential;
    private readonly HttpClient _client;
    private readonly TimeSpan _timeout;
    private string? _previousResponseId;
    private int _inFlight;
    private bool _failed;

    public HostedWriterInvocation(Uri projectEndpoint, string agentName, TokenCredential credential,
        HttpMessageHandler? transport = null, TimeSpan? timeout = null)
    {
        if (!FoundryModel.IsStandardProjectEndpoint(projectEndpoint))
        {
            throw new ArgumentException("A standard Azure Foundry project endpoint is required.", nameof(projectEndpoint));
        }
        if (agentName.Length is < 1 or > 64 ||
            agentName.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_'))
        {
            throw new ArgumentException("A valid Foundry agent name is required.", nameof(agentName));
        }

        _endpoint = new Uri($"{projectEndpoint.AbsoluteUri.TrimEnd('/')}/agents/{agentName}/endpoint/protocols/openai/responses?api-version=v1");
        _credential = credential;
        _timeout = timeout ?? TimeSpan.FromMinutes(2);
        _client = new HttpClient(transport ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false
        })
        { Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task<string> InvokeAsync(string input, string capability, CancellationToken cancellationToken)
    {
        if (!SwarmWorker.IsHostedCapability(capability))
        {
            throw new ArgumentException("A valid Writer turn capability is required.", nameof(capability));
        }
        if (Interlocked.Exchange(ref _inFlight, 1) != 0)
        {
            throw new InvalidOperationException("A Hosted Writer turn is already in progress.");
        }

        try
        {
            if (_failed)
            {
                throw new InvalidOperationException("A failed Hosted Writer session cannot be replayed.");
            }

            _failed = true;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(_timeout);
            var token = await _credential.GetTokenAsync(new TokenRequestContext(["https://ai.azure.com/.default"]), deadline.Token);
            using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
            request.Headers.Add(SwarmWorker.HostedCapabilityHeader, capability);
            request.Content = _previousResponseId is null
                ? JsonContent.Create(new { input, stream = false, background = false })
                : JsonContent.Create(new { input, stream = false, background = false, previous_response_id = _previousResponseId });
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"Hosted Writer invocation failed (HTTP {(int)response.StatusCode}).");
            }

            var (id, text) = ParseCompleted(await response.Content.ReadAsByteArrayAsync(deadline.Token));
            _previousResponseId = id;
            _failed = false;
            return text;
        }
        catch (AuthenticationFailedException)
        {
            throw new InvalidOperationException("Hosted Writer caller authentication failed.");
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            throw new InvalidOperationException("Hosted Writer transport failed without a confirmed completion.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Hosted Writer invocation timed out without a confirmed completion.");
        }
        finally
        {
            Volatile.Write(ref _inFlight, 0);
        }
    }

    private static (string Id, string Text) ParseCompleted(byte[] body)
    {
        try
        {
#pragma warning disable OPENAI001
            if (ModelReaderWriter.Read<ResponseResult>(new BinaryData(body)) is
                { Status: var status, Id: { } id } result && status == ResponseStatus.Completed &&
                !string.IsNullOrWhiteSpace(id) && result.GetOutputText() is { } text && !string.IsNullOrWhiteSpace(text))
            {
                return (id, text);
            }
#pragma warning restore OPENAI001
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException)
        {
            throw new InvalidOperationException("Hosted Writer returned a malformed Responses result.");
        }
        throw new InvalidOperationException("Hosted Writer did not return a completed Responses result with output.");
    }

    public void Dispose() => _client.Dispose();
}
