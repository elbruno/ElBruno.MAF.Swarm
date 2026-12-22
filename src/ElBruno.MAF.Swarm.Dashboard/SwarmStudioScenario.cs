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
    CancellationToken CancellationToken);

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
