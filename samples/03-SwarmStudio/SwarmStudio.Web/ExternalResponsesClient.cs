using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.AI;
using OpenTelemetry;

namespace SwarmStudio.Web;

internal sealed class ExternalResponsesClient : IDisposable
{
    internal const int MaximumRequestBytes = 4096;
    internal const int MaximumResponseBytes = 65536;
    internal const int MaximumResultBytes = 4096;
    internal const string Audience = "https://ai.azure.com/.default";
    private const string AgentName = "external-reviewer-proof";
    private const string ProjectEndpoint = "https://offline.services.ai.azure.com/api/projects/external-agent-proof";
    private static readonly ActivitySource Activities = new("ElBruno.MAF.Swarm.ExternalReviewer");
    private static readonly JsonSerializerOptions JsonOptions = new() { MaxDepth = 16 };

    private readonly Uri _endpoint;
    private readonly TokenCredential _credential;
    private readonly HttpClient _client;
    private readonly TimeSpan _timeout;

    public ExternalResponsesClient(Uri projectEndpoint, TokenCredential credential, HttpMessageHandler transport,
        TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(projectEndpoint);
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentNullException.ThrowIfNull(transport);
        if (projectEndpoint.AbsoluteUri != ProjectEndpoint ||
            projectEndpoint.UserInfo.Length != 0 || projectEndpoint.Query.Length != 0 ||
            projectEndpoint.Fragment.Length != 0 || projectEndpoint.AbsolutePath != "/api/projects/external-agent-proof")
        {
            throw new ArgumentException("External Reviewer requires the approved synthetic HTTPS project endpoint.", nameof(projectEndpoint));
        }

        _endpoint = new Uri($"{ProjectEndpoint}/agents/{AgentName}/endpoint/protocols/openai/responses?api-version=v1");
        _credential = credential;
        _timeout = timeout ?? TimeSpan.FromSeconds(60);
        if (_timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        _client = new HttpClient(new SafeHeadersHandler(transport)) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task<ExternalReviewResult> ReviewAsync(CancellationToken cancellationToken)
    {
        var input = JsonSerializer.SerializeToUtf8Bytes(new
        {
            objective = ExternalReviewContext.RequestObjective,
            draft = ExternalReviewContext.Draft,
            checklist = ExternalReviewContext.Checklist
        }, JsonOptions);
        var requestBody = JsonSerializer.SerializeToUtf8Bytes(new
        {
            input = Encoding.UTF8.GetString(input),
            stream = false,
            background = false
        }, JsonOptions);
        if (requestBody.Length > MaximumRequestBytes)
        {
            throw new InvalidDataException("External review input exceeds the proof limit.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);
        var parentContext = Activity.Current?.Context ?? default;
        using var activity = Activities.StartActivity("External review request", ActivityKind.Client, parentContext);
        activity?.SetTag("server.address", "synthetic-foundry");
        activity?.SetTag("http.request.method", "POST");
        activity?.SetTag("external.request_bytes", requestBody.Length);
        var clock = Stopwatch.StartNew();
        var outcome = "failure";

        try
        {
            var token = await _credential.GetTokenAsync(new TokenRequestContext([Audience]), deadline.Token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(token.Token))
            {
                throw new AuthenticationFailedException("External caller authentication failed.");
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
            request.Content = new ByteArrayContent(requestBody);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };

            HttpResponseMessage response;
            using (SuppressInstrumentationScope.Begin())
            {
                response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                    .ConfigureAwait(false);
            }
            using (response)
            {
                activity?.SetTag("http.response.status_code", (int)response.StatusCode);
                if (!response.IsSuccessStatusCode)
                {
                    throw new InvalidDataException($"External review service returned HTTP {(int)response.StatusCode}.");
                }

                var responseBody = await ReadBoundedAsync(response.Content, deadline.Token).ConfigureAwait(false);
                activity?.SetTag("external.response_bytes", responseBody.Length);
                deadline.Token.ThrowIfCancellationRequested();
                var result = ParseCompleted(responseBody);
                deadline.Token.ThrowIfCancellationRequested();
                if (ContainsCredential(result.Finding, token.Token) ||
                    ContainsCredential(result.ResponseId, token.Token))
                {
                    throw new InvalidOperationException("External review result failed disclosure checks.");
                }

                outcome = "completed";
                return result with
                {
                    RequestBytes = requestBody.Length,
                    ResponseBytes = responseBody.Length,
                    Duration = clock.Elapsed
                };
            }
        }
        catch (AuthenticationFailedException)
        {
            throw new InvalidOperationException("External caller authentication failed.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = "cancelled";
            throw;
        }
        catch (OperationCanceledException)
        {
            outcome = "timed_out";
            throw new TimeoutException("External review exceeded its local deadline.");
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException("External review transport failed without a confirmed result.");
        }
        catch (IOException)
        {
            throw new InvalidOperationException("External review transport failed without a confirmed result.");
        }
        finally
        {
            clock.Stop();
            activity?.SetTag("external.outcome", outcome);
            activity?.SetTag("external.duration_ms", clock.Elapsed.TotalMilliseconds);
            if (outcome != "completed")
            {
                activity?.SetStatus(ActivityStatusCode.Error);
            }
        }
    }

    internal static SocketsHttpHandler CreateSafeTransport() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator()
    };

    private static async Task<byte[]> ReadBoundedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength is > MaximumResponseBytes)
        {
            throw new InvalidDataException("External review response exceeds the proof limit.");
        }

        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        while (buffer.Length <= MaximumResponseBytes)
        {
            var allowed = (int)Math.Min(chunk.Length, MaximumResponseBytes + 1L - buffer.Length);
            var read = await stream.ReadAsync(chunk.AsMemory(0, allowed), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return buffer.ToArray();
            }

            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaximumResponseBytes)
            {
                throw new InvalidDataException("External review response exceeds the proof limit.");
            }
        }

        throw new InvalidDataException("External review response exceeds the proof limit.");
    }

    private static ExternalReviewResult ParseCompleted(byte[] body)
    {
        try
        {
            using var response = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 16 });
            EnsureUniqueProperties(response.RootElement);
            var root = response.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                GetString(root, "status") != "completed" ||
                string.IsNullOrWhiteSpace(GetString(root, "id")) ||
                !TryGetUnique(root, "output", out var output) ||
                output.ValueKind != JsonValueKind.Array || output.GetArrayLength() != 1)
            {
                throw new InvalidDataException("External review did not return one completed Responses result.");
            }

            var item = output[0];
            if (item.ValueKind != JsonValueKind.Object ||
                GetString(item, "type") != "message" ||
                GetString(item, "role") != "assistant" ||
                GetString(item, "status") != "completed" ||
                !TryGetUnique(item, "content", out var content) ||
                content.ValueKind != JsonValueKind.Array || content.GetArrayLength() != 1)
            {
                throw new InvalidDataException("External review returned an unsupported Responses payload.");
            }

            var textItem = content[0];
            if (textItem.ValueKind != JsonValueKind.Object ||
                GetString(textItem, "type") != "output_text" ||
                !TryGetUnique(textItem, "text", out var textValue) ||
                textValue.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException("External review returned an unsupported text payload.");
            }

            var text = textValue.GetString()!;
            if (Encoding.UTF8.GetByteCount(text) > MaximumResultBytes)
            {
                throw new InvalidDataException("External review result exceeds the proof limit.");
            }

            var review = ParseReview(text);
            return new(review.Assessment, review.Finding, GetString(root, "id")!, ReadUsage(root));
        }
        catch (JsonException)
        {
            throw new InvalidDataException("External review returned malformed JSON.");
        }
    }

    private static (string Assessment, string Finding) ParseReview(string text)
    {
        try
        {
            using var review = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 4 });
            var root = review.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("External review result has an invalid shape.");
            }

            EnsureUniqueProperties(root);
            if (root.EnumerateObject().Count() != 2 ||
                !TryGetUnique(root, "assessment", out var assessmentValue) ||
                assessmentValue.ValueKind != JsonValueKind.String ||
                !TryGetUnique(root, "finding", out var findingValue) ||
                findingValue.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException("External review result has an invalid shape.");
            }

            var assessment = assessmentValue.GetString()!;
            var finding = findingValue.GetString()!;
            if (assessment is not ("pass" or "revise") || string.IsNullOrWhiteSpace(finding))
            {
                throw new InvalidDataException("External review result has invalid values.");
            }

            return (assessment, finding);
        }
        catch (JsonException)
        {
            throw new InvalidDataException("External review returned malformed review JSON.");
        }
    }

    private static UsageDetails? ReadUsage(JsonElement root)
    {
        if (!TryGetUnique(root, "usage", out var usage))
        {
            return null;
        }
        if (usage.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("External review usage metadata is invalid.");
        }

        EnsureUniqueProperties(usage);
        long? input = ReadOptionalCount(usage, "input_tokens");
        long? output = ReadOptionalCount(usage, "output_tokens");
        long? total = ReadOptionalCount(usage, "total_tokens");
        long? cached = null;
        if (TryGetUnique(usage, "input_tokens_details", out var details))
        {
            if (details.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("External review usage metadata is invalid.");
            }

            EnsureUniqueProperties(details);
            cached = ReadOptionalCount(details, "cached_tokens");
        }

        return input is null && output is null && total is null && cached is null
            ? null
            : new UsageDetails
            {
                InputTokenCount = input,
                OutputTokenCount = output,
                TotalTokenCount = total,
                CachedInputTokenCount = cached
            };
    }

    private static long? ReadOptionalCount(JsonElement element, string name)
    {
        if (!TryGetUnique(element, name, out var value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var count) || count < 0)
        {
            throw new InvalidDataException("External review usage metadata is invalid.");
        }

        return count;
    }

    private static bool ContainsCredential(string text, string credential)
    {
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(credential));
        var encoded = new[]
        {
            credential,
            Uri.EscapeDataString(credential),
            base64,
            base64.TrimEnd('=').Replace('+', '-').Replace('/', '_'),
            Convert.ToHexString(Encoding.UTF8.GetBytes(credential))
        };
        return encoded.Any(value => value.Length > 0 && text.Contains(value, StringComparison.OrdinalIgnoreCase));
    }

    private static string? GetString(JsonElement element, string name) =>
        TryGetUnique(element, name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool TryGetUnique(JsonElement element, string name, out JsonElement value)
    {
        var found = false;
        value = default;
        foreach (var property in element.EnumerateObject())
        {
            if (property.NameEquals(name))
            {
                if (found)
                {
                    throw new InvalidDataException("External review returned duplicate JSON properties.");
                }

                found = true;
                value = property.Value;
            }
        }

        return found;
    }

    private static void EnsureUniqueProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new InvalidDataException("External review returned duplicate JSON properties.");
                }

                EnsureUniqueProperties(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                EnsureUniqueProperties(item);
            }
        }
    }

    public void Dispose() => _client.Dispose();

    private sealed class SafeHeadersHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Remove("traceparent");
            request.Headers.Remove("baggage");
            request.Headers.Remove("tracestate");
            TraceContextOnlyPropagator.Instance.Inject(Activity.Current, request, (carrier, name, value) =>
            {
                if (carrier is HttpRequestMessage message && name.Equals("traceparent", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(value))
                {
                    message.Headers.TryAddWithoutValidation(name, value);
                }
            });
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class TraceContextOnlyPropagator : DistributedContextPropagator
    {
        private static readonly DistributedContextPropagator W3c = DistributedContextPropagator.CreateW3CPropagator();
        private static readonly IReadOnlyCollection<string> HeaderFields = ["traceparent"];
        public static TraceContextOnlyPropagator Instance { get; } = new();

        public override IReadOnlyCollection<string> Fields => HeaderFields;

        public override void Inject(Activity? activity, object? carrier, PropagatorSetterCallback? setter) =>
            W3c.Inject(activity, carrier, (target, key, value) =>
            {
                if (key.Equals("traceparent", StringComparison.OrdinalIgnoreCase))
                {
                    setter?.Invoke(target, key, value);
                }
            });

        public override void ExtractTraceIdAndState(object? carrier, PropagatorGetterCallback? getter,
            out string? traceParent, out string? traceState)
        {
            W3c.ExtractTraceIdAndState(carrier, getter, out traceParent, out _);
            traceState = null;
        }

        public override IEnumerable<KeyValuePair<string, string?>> ExtractBaggage(object? carrier,
            PropagatorGetterCallback? getter) => [];
    }
}

internal sealed record ExternalReviewResult(string Assessment, string Finding, string ResponseId, UsageDetails? Usage)
{
    public int RequestBytes { get; init; }
    public int ResponseBytes { get; init; }
    public TimeSpan Duration { get; init; }
}
