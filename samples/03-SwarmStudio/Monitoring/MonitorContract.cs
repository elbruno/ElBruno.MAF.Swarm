using System.Collections.Immutable;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ElBruno.MAF.Swarm;
using ElBruno.MAF.Swarm.Dashboard;

namespace SwarmStudio.Monitoring;

internal static class MonitorContract
{
    public const string DefaultApplication = "Swarm Studio";
    public const int MaxRuns = 4;
    public const int MaxBytes = 1024 * 1024;
    public static bool ValidId(string id) => id == DefaultApplication ||
        id.Length is > 0 and <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    private static readonly JsonSerializerOptions DisplayJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };
    public static readonly JsonSerializerOptions Json = new(DisplayJson) { Converters = { new ExecutionConverter() } };

    // Profiles are selected by the producer. Only bounded display labels cross the wire.
    private sealed class ExecutionConverter : JsonConverter<SwarmAgentExecution>
    {
        private static string? Alias(string? value) => value is { Length: > 0 and <= 80 } &&
            char.IsAsciiLetterOrDigit(value[0]) && value.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '_' or '.') &&
            !Guid.TryParse(value, out _) && !value.Contains(".azure.", StringComparison.OrdinalIgnoreCase) &&
            !value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? value : null;

        private static SwarmAgentExecution Labels(SwarmAgentExecution value) =>
            new(value.Origin, Alias(value.Service), Alias(value.Deployment), Alias(value.Provider));

        public override SwarmAgentExecution? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            using var element = JsonDocument.ParseValue(ref reader);
            try
            {
                return element.Deserialize<SwarmAgentExecution>(DisplayJson) is { } value ? Labels(value) : null;
            }
            catch (JsonException)
            {
                // An unsupported optional origin or field must not discard a valid run.
                return null;
            }
        }

        public override void Write(Utf8JsonWriter writer, SwarmAgentExecution value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, Labels(value), DisplayJson);
    }

    public static bool Local(HttpContext context) =>
        context.Request.IsHttps && context.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip)
        && context.Request.Host.Host is "localhost" or "127.0.0.1" or "[::1]";

    public static bool Authorized(HttpContext context, string expected)
    {
        var supplied = context.Request.Headers.Authorization.ToString();
        context.Request.Headers.Remove("Authorization");
        context.Response.Headers.CacheControl = "no-store";
        return Local(context) && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(supplied), Encoding.UTF8.GetBytes(expected));
    }
}

internal sealed record RunIdentity(string Application, Guid RunId);
internal sealed record RunCatalog(int Version, string Application, RunSummary[] Runs, Guid? Unavailable = null);
internal sealed record RunSummary(Guid RunId, Guid Instance, SwarmStudioPhase Phase, SwarmRunStatus? Status,
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, int AgentCount);

// Deliberately exclude Scenario, Provider, raw errors and the host's SwarmResult.
internal sealed record Snapshot(SwarmStudioPhase Phase, DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt,
    SwarmRunStatus? Status, string? Objective, string? Output, ImmutableArray<SwarmAgentView> Agents,
    ImmutableList<SwarmMessage> Messages, ImmutableArray<SwarmTask> Tasks, ImmutableList<SwarmActivitySpan> Activity,
    int Tools, int FailedTools, int Calls, long CoreSequence, string? TraceId = null)
{
    public static Snapshot From(SwarmDashboardState state, long coreSequence) =>
        new(state.Phase, state.StartedAt, state.FinishedAt, state.Status, state.SubmittedObjective, state.Output,
            state.Agents, state.Messages, state.Tasks, state.Activity, state.ToolInvocations,
            state.FailedToolInvocations, state.ModelCalls, coreSequence, state.TraceId?.ToHexString());

    public SwarmDashboardState Restore(Guid id) => new()
    {
        RunId = id,
        TraceId = TraceId is { Length: 32 } && TraceId.All(char.IsAsciiHexDigitLower) && TraceId.Any(c => c != '0')
            ? ActivityTraceId.CreateFromString(TraceId) : null,
        Phase = Phase,
        StartedAt = StartedAt,
        FinishedAt = FinishedAt,
        Status = Status,
        SubmittedObjective = Objective,
        Output = Output,
        Agents = Agents,
        Messages = Messages,
        Tasks = Tasks,
        Activity = Activity,
        ToolInvocations = Tools,
        FailedToolInvocations = FailedTools,
        ModelCalls = Calls
    };
}

internal sealed record Frame(int Version, string Application, Guid RunId, long Sequence, string Kind, Update Payload);

internal sealed record Update(Snapshot? Snapshot = null, SwarmEvent? Event = null, string? Agent = null,
    SwarmModelMetrics? Metrics = null, int? Calls = null, SwarmRunStatus? Status = null,
    DateTimeOffset? End = null, string? Output = null)
{
    public SwarmDashboardState Apply(string kind, SwarmDashboardState state) => kind switch
    {
        "event" when Event is { } e && e.RunId == state.RunId => e.Kind == SwarmEventKind.SwarmFinished
            ? state with { FinishedAt = e.Timestamp } : state.Apply(e),
        "metrics" when Agent is not null && Metrics is not null => state.WithModelMetrics(Agent, Metrics),
        "calls" when Calls is { } calls => state with { ModelCalls = calls },
        "stopping" => state with { Phase = SwarmStudioPhase.Stopping },
        "terminal" when Status is { } status && End is { } end => Finish(state, status, end),
        _ => throw new InvalidDataException("Unknown monitoring update.")
    };

    private SwarmDashboardState Finish(SwarmDashboardState state, SwarmRunStatus status, DateTimeOffset end)
    {
        var finished = state.Finish(status, null, end);
        if (status != SwarmRunStatus.Completed || Output is null)
        {
            return finished;
        }

        var index = finished.Messages.FindLastIndex(m => m.Type == SwarmMessageType.FinalOutput);
        return finished with
        {
            Output = Output,
            Messages = index < 0 ? finished.Messages : finished.Messages.SetItem(index, finished.Messages[index] with { Content = Output })
        };
    }
}
