using System.Diagnostics;

namespace ElBruno.MAF.Swarm.Dashboard;

/// <summary>Where the agent runs relative to the Swarm runtime, not where its model runs.</summary>
public enum SwarmExecutionOrigin { Unknown, InProcess, RemoteService, ExternalAgent }

/// <summary>Studio recording selection. It is kept separate from the reusable Dashboard package.</summary>
public enum SwarmStudioRecordingMode { Disabled, MetadataOnly, IncludeContent }

/// <summary>Host-approved display labels. A deployment alias does not identify a provider's model revision.</summary>
public sealed record SwarmAgentExecution(SwarmExecutionOrigin Origin, string? Service = null,
    string? Deployment = null, string? Provider = null);

/// <summary>How an agent is presented. The dashboard works with any agent name; unknown agents get a fallback avatar.</summary>
public sealed record SwarmAgentProfile(string Name, string DisplayName, string Role, string? AvatarUrl = null)
{
    public SwarmAgentExecution? Execution { get; init; }
}

/// <summary>Obsolete. The Dashboard no longer shows run options such as a simulation speed.</summary>
[Obsolete("The Dashboard ignores run options. Swarm Studio no longer has a simulation mode or speed selector.")]
public sealed record SwarmRunOptions(string Label, IReadOnlyList<string> Values, string Default);

/// <summary>Everything a hosted swarm run needs from the dashboard.</summary>
/// <param name="OnEvent">Pass to <c>Swarm.RunAsync</c> so the dashboard sees genuine execution events.</param>
/// <param name="OnModelCall">Optional: call once per logical model call when the host can measure it.</param>
/// <param name="Option">The value passed to <see cref="SwarmStudioSession.Start(string?)"/>. The Dashboard toolbar passes null.</param>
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

    /// <summary>Report the actual run activity's trace ID at startup, if tracing is enabled.</summary>
    public Action<ActivityTraceId>? ReportTraceId { get; init; }
}

/// <summary>An editable Playground objective. Templates hold objectives only, never agent responses or results.</summary>
/// <param name="Name">Short label for the template card.</param>
/// <param name="Objective">The objective placed in the editable prompt.</param>
/// <param name="Icon">Card icon: article (default), comparison, or talk.</param>
public sealed record SwarmObjectiveTemplate(string Name, string Objective, string Icon = "article");

/// <summary>The model provider shown in the toolbar. The host owns the provider; the Dashboard only displays it.</summary>
/// <param name="Name">Provider name, for example the service that runs inference.</param>
/// <param name="Model">Optional deployment or model name supplied by the host.</param>
public sealed record SwarmProviderInfo(string Name, string? Model = null)
{
    /// <summary>Optional note shown under the Playground prompt, for example about charges or tool limits.</summary>
    public string? Note { get; init; }

    /// <summary>Steps shown while the provider is not configured. While any are present, Run is disabled.</summary>
    public IReadOnlyList<SwarmSetupStep> SetupSteps { get; init; } = [];

    public bool IsConfigured => SetupSteps.Count == 0;
}

/// <summary>One configuration step, with an optional command the user can copy.</summary>
public sealed record SwarmSetupStep(string Text, string? Command = null);

/// <summary>Logical model calls and cumulative provider-reported usage. Missing token values are never estimated.</summary>
public sealed record SwarmModelMetrics(int Calls, long? InputTokens, long? OutputTokens, long? TotalTokens,
    TimeSpan ModelTime, bool UsageIncomplete, string? LastError = null)
{
    /// <summary>False when a historical recording did not report model-call count.</summary>
    public bool CallsKnown { get; init; } = true;

    /// <summary>False when model duration was not reported by the recording.</summary>
    public bool ModelTimeKnown { get; init; } = true;

    /// <summary>Provider-reported input tokens read from a prompt cache. They are part of <see cref="InputTokens"/>; null when never reported.</summary>
    public long? CachedInputTokens { get; init; }

    /// <summary>True when some calls reported input tokens without a cached-input count.</summary>
    public bool CachedInputIncomplete { get; init; }
}

/// <summary>Describes the swarm the dashboard runs and visualizes: its agents, default objective and execution callback.</summary>
/// <param name="Objective">Default objective, used when no <see cref="SwarmObjectiveTemplate"/> is supplied.</param>
/// <param name="Agents">Agent profiles, in display order.</param>
/// <param name="RunAsync">Builds and runs the host's agents with <see cref="SwarmRunRequest.Objective"/>.</param>
public sealed record SwarmStudioScenario(
    string Objective,
    IReadOnlyList<SwarmAgentProfile> Agents,
    Func<SwarmRunRequest, Task<SwarmResult>> RunAsync)
{
    /// <summary>Obsolete and ignored. The Dashboard no longer has a simulation mode.</summary>
    [Obsolete("Ignored by the Dashboard. Swarm Studio no longer has a simulation mode.")]
    public bool IsSimulation { get; init; }

    /// <summary>Obsolete and ignored. Every objective is editable.</summary>
    [Obsolete("Ignored by the Dashboard. Every objective is editable.")]
    public string? ObjectiveNote { get; init; }

    /// <summary>One or two sentences shown before the first run to explain how this swarm collaborates.</summary>
    public string? Description { get; init; }

    /// <summary>Obsolete and ignored. The Dashboard no longer shows run options.</summary>
    [Obsolete("Ignored by the Dashboard. Swarm Studio no longer has a simulation mode or speed selector.")]
    public SwarmRunOptions? Options { get; init; }
}
