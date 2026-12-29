using ElBruno.MAF.Swarm;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace FoundrySwarm;

internal static class ArticleAgents
{
    public static SwarmOptions RunOptions => new() { MaxConcurrency = 2, MaxTurns = 30, Timeout = TimeSpan.FromMinutes(5) };

    public static Swarm Build(Func<string, IChatClient> clientFor, SwarmOptions options, bool article = true,
        Func<AIAgent, AIAgent>? wrapAgent = null, AIAgent? writer = null, AIAgent? researcher = null,
        AIAgent? reviewer = null, AIAgent? externalReviewer = null, string? coordinatorInstructions = null)
    {
        var builder = SwarmBuilder.Create()
        .WithCoordinator(CreateAgent("coordinator", coordinatorInstructions ?? ArticleAgentInstructions.Coordinator(article)))
        .AddAgent("researcher", researcher ?? CreateAgent("researcher", ArticleAgentInstructions.Researcher))
        .AddAgent("writer", writer ?? CreateAgent("writer", ArticleAgentInstructions.Writer(article)))
        .AddAgent("reviewer", reviewer ?? CreateAgent("reviewer", ArticleAgentInstructions.Reviewer));
        if (externalReviewer is not null)
        {
            builder.AddAgent("external-reviewer", externalReviewer);
        }

        return builder.Build(options);

        AIAgent CreateAgent(string name, string instructions)
        {
            var agent = Create(clientFor, name, instructions);
            return wrapAgent?.Invoke(agent) ?? agent;
        }
    }

    private static ChatClientAgent Create(Func<string, IChatClient> clientFor, string name, string instructions) => new(clientFor(name), new ChatClientAgentOptions
    {
        Name = name,
        ChatOptions = new ChatOptions { Instructions = instructions },
        UseProvidedChatClientAsIs = true
    });
}
