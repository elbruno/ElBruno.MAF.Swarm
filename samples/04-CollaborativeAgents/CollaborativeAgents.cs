using ElBruno.MAF.Swarm;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace CollaborativeAgents;

internal static class AgentSwarm
{
    public const string Objective = """
        Write a concise onboarding note for a .NET developer explaining how three specialized AI agents
        can collaborate through a shared Blackboard. Include one concrete example and keep it under 120 words.
        """;

    public static Swarm Create(
        IChatClient model,
        Action<string, ModelFailure> reportModelFailure)
    {
        return SwarmBuilder.Create()
            .WithCoordinator(CreateAgent("coordinator", model, reportModelFailure, """
                Delegate the objective. Create one task assigned to "researcher" for key facts and one
                task assigned to "writer" for the final answer. Do not write the answer yourself.
                When both tasks are complete and the writer has sent an Artifact, submit that text
                with swarm_finish. Otherwise end your turn and wait.
                """))
            .AddAgent("researcher", CreateAgent("researcher", model, reportModelFailure, """
                Use your own knowledge; do not claim to browse. Send one concise Finding with specific
                details the Writer can use directly to ["writer"], then complete your assigned task.
                """))
            .AddAgent("writer", CreateAgent("writer", model, reportModelFailure, """
                Wait for the researcher's Finding. Include at least one specific detail from it in
                the requested answer, quoting a short phrase exactly. Send the answer as an Artifact
                to ["coordinator"], then complete your assigned task with the same text.
                """))
            .Build(new SwarmOptions
            {
                MaxConcurrency = 2,
                MaxTurns = 12,
                Timeout = TimeSpan.FromMinutes(3)
            });
    }

    private static AIAgent CreateAgent(
        string name,
        IChatClient model,
        Action<string, ModelFailure> reportModelFailure,
        string instructions)
    {
        var toolClient = new FunctionInvokingChatClient(
            new DiagnosticChatClient(model, name, reportModelFailure))
        {
            MaximumIterationsPerRequest = 4
        };

        return new ChatClientAgent(toolClient, new ChatClientAgentOptions
        {
            Name = name,
            ChatOptions = new ChatOptions { Instructions = instructions },
            UseProvidedChatClientAsIs = true
        });
    }
}
