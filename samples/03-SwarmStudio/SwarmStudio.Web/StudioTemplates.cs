using ElBruno.MAF.Swarm;
using ElBruno.MAF.Swarm.Dashboard;

namespace SwarmStudio.Web;

// What Studio shows: the four real agents and editable starting objectives. Templates never contain answers.
internal static class StudioTemplates
{
    public static IReadOnlyList<SwarmAgentProfile> Agents(string? deployment) =>
    [
        new("coordinator", "Coordinator", "Plans and coordinates the work.", SwarmDashboardImages.CoordinatorBee)
        { Execution = new(SwarmExecutionOrigin.InProcess, "swarmstudio", deployment, StudioFoundry.ProviderName) },
        new("researcher", "Researcher", "Finds relevant information.", SwarmDashboardImages.ResearcherBee)
        { Execution = new(SwarmExecutionOrigin.RemoteService, "researcher", deployment, StudioFoundry.ProviderName) },
        new("writer", "Writer", "Drafts and revises.", SwarmDashboardImages.WriterBee)
        { Execution = new(SwarmExecutionOrigin.RemoteService, "writer", deployment, StudioFoundry.ProviderName) },
        new("reviewer", "Reviewer", "Reviews and improves the result.", SwarmDashboardImages.ReviewerBee)
        { Execution = new(SwarmExecutionOrigin.RemoteService, "reviewer", deployment, StudioFoundry.ProviderName) },
    ];

    public static IReadOnlyList<SwarmObjectiveTemplate> Objectives { get; } =
    [
        new("Technical article",
            "Write a short introduction to Microsoft.Extensions.AI for C# developers. Include a small IChatClient example and explain how to test it without calling a model."),
        new("Comparison",
            "Compare local and cloud-hosted AI models for a .NET application. Explain the main trade-offs and recommend when to use each approach.",
            "comparison"),
        new("Talk abstract",
            "Create a conference session title and abstract for a 30-minute developer session about building collaborative AI agent swarms with .NET and Microsoft Agent Framework.",
            "talk"),
    ];

    public static SwarmStudioScenario Scenario(Func<SwarmRunRequest, Task<SwarmResult>> runAsync, string? deployment = null) =>
        new(Objectives[0].Objective, Agents(deployment), runAsync)
        {
            Description = "The coordinator delegates work on a shared Blackboard. Agents claim open tasks, message each other directly "
                + "and review drafts before the coordinator submits the result. The models decide each step, so runs can differ."
        };
}
