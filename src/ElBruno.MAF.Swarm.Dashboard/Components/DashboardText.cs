using Microsoft.JSInterop;

namespace ElBruno.MAF.Swarm.Dashboard.Components;

// Display helpers shared by the dashboard components.
internal static class DashboardText
{
    public const string SystemSender = "swarm";

    public static string? Origin(SwarmAgentProfile profile) => profile.Execution?.Origin switch
    {
        SwarmExecutionOrigin.InProcess => "In-process",
        SwarmExecutionOrigin.RemoteService => "Remote service",
        SwarmExecutionOrigin.ExternalAgent => "External agent",
        _ => null
    };

    public static string Avatar(SwarmAgentProfile profile) =>
        string.Equals(profile.Name, SystemSender, StringComparison.OrdinalIgnoreCase) ? SwarmDashboardImages.Logo :
        string.IsNullOrWhiteSpace(profile.AvatarUrl) ? SwarmDashboardImages.DefaultBee : profile.AvatarUrl;

    public static string DisplayName(SwarmDashboardState state, string name) =>
        string.Equals(name, SystemSender, StringComparison.OrdinalIgnoreCase) ? "Swarm" : state.ProfileFor(name).DisplayName;

    public static string Css(SwarmAgentState state) => state.ToString().ToLowerInvariant();

    public static string Css(SwarmMessageType type) => type.ToString().ToLowerInvariant();

    public static string Label(SwarmMessageType type) => type switch
    {
        SwarmMessageType.TaskOpened => "Task opened",
        SwarmMessageType.TaskClaimed => "Task claimed",
        SwarmMessageType.TaskCompleted => "Task completed",
        SwarmMessageType.FinalOutput => "Final output",
        _ => type.ToString()
    };

    public static string Status(SwarmDashboardState state) => state.Phase switch
    {
        SwarmStudioPhase.Idle => "Ready",
        SwarmStudioPhase.Running => "Running",
        SwarmStudioPhase.Stopping => "Stopping",
        _ => state.Status switch
        {
            SwarmRunStatus.TurnLimitReached => "Turn limit reached",
            SwarmRunStatus.TimedOut => "Timed out",
            { } status => status.ToString(),
            null => "Finished"
        }
    };

    public static string StatusCss(SwarmDashboardState state) => state.Phase switch
    {
        SwarmStudioPhase.Idle => "idle",
        SwarmStudioPhase.Running => "running",
        SwarmStudioPhase.Stopping => "stopping",
        _ => state.Status == SwarmRunStatus.Completed ? "completed" : state.Status == SwarmRunStatus.Cancelled ? "cancelled" : "failed"
    };

    /// <summary>Run needs an idle session, a configured provider (when one is shown) and a non-blank objective.</summary>
    public static bool CanRun(SwarmDashboardState state, SwarmProviderInfo? provider, string objective) =>
        !state.IsActive && provider?.IsConfigured != false && !string.IsNullOrWhiteSpace(objective);

    public static string Clock(TimeSpan time) => time.TotalHours >= 1
        ? time.ToString(@"h\:mm\:ss")
        : time.ToString(@"mm\:ss");

    public static string Relative(SwarmDashboardState state, DateTimeOffset at) =>
        state.StartedAt is { } start ? Clock(at < start ? TimeSpan.Zero : at - start) : "--:--";

    public static string ShortId(Guid id) => id.ToString("N")[..6];

    public const string ScriptPath = "./_content/ElBruno.MAF.Swarm.Dashboard/swarm-dashboard.js";

    public static async Task<bool> CopyAsync(IJSRuntime js, string text)
    {
        try
        {
            await using var module = await js.InvokeAsync<IJSObjectReference>("import", ScriptPath);
            return await module.InvokeAsync<bool>("copyText", text);
        }
        catch (JSDisconnectedException)
        {
            return false;
        }
    }

    public static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s";

    public static string Tokens(SwarmModelMetrics metrics) =>
        $"{Count(metrics.InputTokens)} / {Count(metrics.OutputTokens)} / {Count(metrics.TotalTokens)}" +
        (metrics.UsageIncomplete && (metrics.InputTokens ?? metrics.OutputTokens ?? metrics.TotalTokens) is not null ? " (partial)" : "");

    private static string Count(long? value) => value?.ToString("N0") ?? "N/A";

    public static bool IsAddressedTo(SwarmMessage message, string agent) => message.Recipients.IsEmpty
        ? !string.Equals(message.Sender, agent, StringComparison.OrdinalIgnoreCase)
        : message.Recipients.Contains(agent, StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the agent published the message or received it, including public broadcasts.</summary>
    public static bool Involves(SwarmMessage message, string agent) => RouteDirection(message, agent) is not null;

    /// <summary>The newest message that represents communication, used for highlighted routes.</summary>
    public static SwarmMessage? LatestRoute(SwarmDashboardState state) => state.Messages.LastOrDefault();

    /// <summary>
    /// How the latest message relates to an agent: "out" when it published it, "in" when it is addressed to it,
    /// "broadcast" for public messages, or null. FinalOutput is never routed to agents by the runtime.
    /// </summary>
    public static string? RouteDirection(SwarmMessage? message, string agent)
    {
        if (message is null)
        {
            return null;
        }

        if (string.Equals(message.Sender, agent, StringComparison.OrdinalIgnoreCase))
        {
            return "out";
        }

        if (message.Type == SwarmMessageType.FinalOutput)
        {
            return null;
        }

        return message.Recipients.IsEmpty ? "broadcast"
            : message.Recipients.Contains(agent, StringComparer.OrdinalIgnoreCase) ? "in" : null;
    }

    public static string TaskTitle(SwarmDashboardState state, Guid? taskId) =>
        taskId is { } id && state.Tasks.FirstOrDefault(task => task.Id == id) is { } task ? task.Content : "";
}
