using ElBruno.MAF.Swarm;
using ElBruno.MAF.Swarm.Dashboard;
using HelloSwarm;

namespace SwarmStudio.Web;

// Swarm Studio runs the scripted HelloSwarm scenario. This file only adds presentation details and simulated pacing.
internal static class HelloSwarmScenario
{
    private static readonly Dictionary<string, TimeSpan> Speeds = new()
    {
        ["Fast"] = TimeSpan.FromMilliseconds(250),
        ["Normal"] = TimeSpan.FromMilliseconds(1200),
        ["Slow"] = TimeSpan.FromMilliseconds(2500),
    };

    // The dashboard is name-agnostic; the sample decides how each of its agents looks.
    private static readonly SwarmAgentProfile[] Agents =
    [
        new("coordinator", "Coordinator", "Organizes the work and delivers the result", SwarmDashboardImages.CoordinatorBee),
        new("researcher", "Researcher", "Finds technical information", SwarmDashboardImages.ResearcherBee),
        new("reviewer", "Reviewer", "Reviews and approves the article", SwarmDashboardImages.ReviewerBee),
        new("writer", "Writer", "Drafts and revises the article", SwarmDashboardImages.WriterBee),
    ];

    public static SwarmStudioScenario Definition { get; } = new(ArticleSwarm.Objective, Agents, RunAsync)
    {
        IsSimulation = true,
        ObjectiveNote = "Scripted simulation with a fixed objective",
        Description = "Four scripted agents write a short technical article. The coordinator splits the objective into tasks, "
            + "the others claim or receive them, ask each other questions, and publish results until the coordinator delivers the article.",
        Options = new SwarmRunOptions("Speed", [.. Speeds.Keys], "Normal"),
    };

    // Each simulated model call waits for the selected delay; the collaboration logic and order stay the same.
    private static Task<SwarmResult> RunAsync(SwarmRunRequest request) => ArticleSwarm.RunAsync(
        request.OnEvent,
        request.CancellationToken,
        request.OnModelCall,
        Speeds.GetValueOrDefault(request.Option ?? "", Speeds["Normal"]));
}
