using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Server;
using SwarmStudio.WorkerDefaults;

namespace SwarmStudio.Web;

// Each capability selects one turn's runtime closures, already bound to its run and worker.
internal sealed class TurnBridge
{
    private static readonly HashSet<string> Allowed =
        ["swarm_publish", "swarm_read_messages", "swarm_claim_task", "swarm_complete_task", "swarm_create_task"];

    private readonly ConcurrentDictionary<string, Lease> _active = new();
    internal int ActiveTurns => _active.Count;

    public Lease Register(string workerName, IEnumerable<AITool> tools, TimeSpan lifetime,
        CancellationToken cancellationToken)
    {
        if (!SwarmWorker.IsWorker(workerName))
        {
            throw new ArgumentOutOfRangeException(nameof(workerName), "Only registered worker identities can receive a turn capability.");
        }

        var lease = new Lease(_active, workerName, lifetime, cancellationToken);
        foreach (var tool in tools.OfType<AIFunction>().Where(tool => Allowed.Contains(tool.Name)))
        {
            lease.Tools.Add(McpServerTool.Create(new TurnFunction(tool, lease)));
        }

        _active[lease.Token] = lease;
        return lease;
    }

    internal sealed class Lease(ConcurrentDictionary<string, Lease> active, string workerName, TimeSpan lifetime,
        CancellationToken cancellationToken) : IDisposable
    {
        private readonly DateTimeOffset _expires = DateTimeOffset.UtcNow + lifetime;
        public string Token { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        public string WorkerName { get; } = workerName;
        public List<McpServerTool> Tools { get; } = [];
        public bool IsActive => !cancellationToken.IsCancellationRequested && DateTimeOffset.UtcNow < _expires && active.ContainsKey(Token);
        public void Dispose() => active.TryRemove(Token, out _);
    }

    // Recheck at invocation: the turn may have ended since HTTP authorization.
    private sealed class TurnFunction(AIFunction inner, Lease lease) : DelegatingAIFunction(inner)
    {
        protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) =>
            lease.IsActive ? base.InvokeCoreAsync(arguments, cancellationToken)
                : throw new InvalidOperationException("The worker turn has ended.");
    }

    public static void AddBlackboard(IServiceCollection services)
    {
        services.AddSingleton<TurnBridge>();
        services.AddMcpServer().WithHttpTransport(transport =>
        {
            transport.Stateless = true;
            transport.ConfigureSessionOptions = (context, server, _) =>
            {
                var lease = (Lease)context.Items[typeof(Lease)]!;
                server.ToolCollection = [];
                foreach (var tool in lease.Tools)
                {
                    server.ToolCollection.Add(tool);
                }

                return Task.CompletedTask;
            };
        });
    }

    public static void MapBlackboard(WebApplication app)
    {
        var bridge = app.Services.GetRequiredService<TurnBridge>();
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/mcp"))
            {
                var header = context.Request.Headers.Authorization.ToString();
                var workerName = context.Request.Headers[SwarmWorker.WorkerHeader].ToString();
                if (!context.Request.IsHttps || !header.StartsWith("Bearer ", StringComparison.Ordinal) ||
                    !bridge._active.TryGetValue(header[7..], out var lease) || !lease.IsActive ||
                    !string.Equals(workerName, lease.WorkerName, StringComparison.Ordinal))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }

                context.Items[typeof(Lease)] = lease;
                context.Request.Headers.Remove("Authorization");
                context.Request.Headers.Remove(SwarmWorker.WorkerHeader);
            }

            await next(context);
        });
        app.MapMcp("/mcp");
    }
}
