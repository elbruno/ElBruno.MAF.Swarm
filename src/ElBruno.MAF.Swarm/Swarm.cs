using Microsoft.Agents.AI;

namespace ElBruno.MAF.Swarm;

public sealed class Swarm
{
    private readonly string _coordinator;
    private readonly KeyValuePair<string, AIAgent>[] _agents;
    private readonly SwarmOptions _options;

    internal Swarm(string coordinator, KeyValuePair<string, AIAgent>[] agents, SwarmOptions options)
    {
        _coordinator = coordinator;
        _agents = agents;
        _options = options;
    }

    /// <summary>Runs the Swarm with fresh state and reports ordered events through the optional callback.</summary>
    public Task<SwarmResult> RunAsync(
        string objective,
        Action<SwarmEvent>? onEvent = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objective);
        return new SwarmRun(_coordinator, _agents, _options, objective, onEvent).RunAsync(cancellationToken);
    }
}
