using Microsoft.Agents.AI;

namespace ElBruno.MAF.Swarm;

public sealed class SwarmBuilder
{
    private readonly Dictionary<string, AIAgent> _agents = new(StringComparer.OrdinalIgnoreCase);
    private string? _coordinator;

    private SwarmBuilder() { }

    public static SwarmBuilder Create() => new();

    public SwarmBuilder WithCoordinator(AIAgent agent, string name = "coordinator")
    {
        if (_coordinator is not null)
        {
            throw new InvalidOperationException("A coordinator is already registered.");
        }

        AddAgent(name, agent);
        _coordinator = name;
        return this;
    }

    public SwarmBuilder AddAgent(string name, AIAgent agent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(agent);
        if (name.Equals(Blackboard.SystemSender, StringComparison.OrdinalIgnoreCase) ||
            name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
        {
            throw new ArgumentException("Use letters, digits, hyphens or underscores; 'swarm' is reserved.", nameof(name));
        }

        if (_agents.ContainsKey(name) || _agents.Values.Any(registered => ReferenceEquals(registered, agent)))
        {
            throw new ArgumentException("An agent with this name or instance is already registered.", nameof(name));
        }

        _agents.Add(name, agent);
        return this;
    }

    public Swarm Build(SwarmOptions? options = null)
    {
        if (_coordinator is null)
        {
            throw new InvalidOperationException("Register a coordinator before building a Swarm.");
        }

        options ??= new();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxConcurrency);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxTurns);
        if (options.Timeout <= TimeSpan.Zero || options.Timeout.TotalMilliseconds > uint.MaxValue - 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options.Timeout));
        }

        return new(_coordinator, _agents.ToArray(), options);
    }
}

public sealed record SwarmOptions
{
    public int MaxConcurrency { get; init; } = 4;
    public int MaxTurns { get; init; } = 50;
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);
}
