namespace ElBruno.MAF.Swarm.Dashboard;

/// <summary>How an agent is presented. The dashboard works with any agent name; unknown agents get a fallback avatar.</summary>
public sealed record SwarmAgentProfile(string Name, string DisplayName, string Role, string? AvatarUrl = null);

/// <summary>Optional choices offered before a run starts, such as a simulation speed.</summary>
public sealed record SwarmRunOptions(string Label, IReadOnlyList<string> Values, string Default);

/// <summary>Everything a hosted swarm run needs from the dashboard.</summary>
/// <param name="OnEvent">Pass to <c>Swarm.RunAsync</c> so the dashboard sees genuine execution events.</param>
/// <param name="OnModelCall">Optional: call once per logical model call when the host can measure it.</param>
/// <param name="Option">The selected <see cref="SwarmRunOptions"/> value, if any.</param>
/// <param name="CancellationToken">Pass to the run so it can be stopped by the host.</param>
public sealed record SwarmRunRequest(
    Action<SwarmEvent> OnEvent,
    Action OnModelCall,
    string? Option,
    CancellationToken CancellationToken)
{
    /// <summary>The submitted objective, captured before execution starts.</summary>
    public string Objective { get; init; } = "";

    /// <summary>Replace one agent's cumulative model metrics. Report from the host's model client, not the scheduler.</summary>
    public Action<string, SwarmModelMetrics>? ReportModelMetrics { get; init; }
}

/// <summary>Optional live execution for Playground. The host owns authentication, agents and diagnostic sanitization.</summary>
public sealed record SwarmStudioLiveProvider(string Name, Func<SwarmRunRequest, Task<SwarmResult>>? RunAsync)
{
    public string? Deployment { get; init; }
    public string? UnavailableReason { get; init; }
}

/// <summary>Logical model calls and cumulative provider-reported usage. Missing token values are never estimated.</summary>
public sealed record SwarmModelMetrics(int Calls, long? InputTokens, long? OutputTokens, long? TotalTokens,
    TimeSpan ModelTime, bool UsageIncomplete, string? LastError = null)
{
    /// <summary>Provider-reported input tokens read from a prompt cache. They are part of <see cref="InputTokens"/>; null when never reported.</summary>
    public long? CachedInputTokens { get; init; }

    /// <summary>True when some calls reported input tokens without a cached-input count.</summary>
    public bool CachedInputIncomplete { get; init; }
}

/// <summary>Describes a swarm that the dashboard can run and visualize.</summary>
public sealed record SwarmStudioScenario(
    string Objective,
    IReadOnlyList<SwarmAgentProfile> Agents,
    Func<SwarmRunRequest, Task<SwarmResult>> RunAsync)
{
    /// <summary>True when agents use simulated models. Simulated calls are labeled as such and no token usage is shown.</summary>
    public bool IsSimulation { get; init; }

    /// <summary>Short note shown next to the objective, for example to explain that a scripted objective is fixed.</summary>
    public string? ObjectiveNote { get; init; }

    /// <summary>One or two sentences shown before the first run to explain how this swarm collaborates.</summary>
    public string? Description { get; init; }

    public SwarmRunOptions? Options { get; init; }

    /// <summary>Short label for this scenario's Playground template card.</summary>
    public string? TemplateName { get; init; }

    /// <summary>Optional card icon: article (default), comparison, or talk.</summary>
    public string? TemplateIcon { get; init; }
}
