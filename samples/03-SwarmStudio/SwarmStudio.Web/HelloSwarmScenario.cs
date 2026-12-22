using ElBruno.MAF.Swarm;
using ElBruno.MAF.Swarm.Dashboard;
using HelloSwarm;

namespace SwarmStudio.Web;

// The sample owns the predefined content; all three scripts exercise the same HelloSwarm collaboration.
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
        new("coordinator", "Coordinator", "Plans and coordinates the work.", SwarmDashboardImages.CoordinatorBee),
        new("researcher", "Researcher", "Finds relevant information.", SwarmDashboardImages.ResearcherBee),
        new("writer", "Writer", "Produces the content.", SwarmDashboardImages.WriterBee),
        new("reviewer", "Reviewer", "Reviews and improves the result.", SwarmDashboardImages.ReviewerBee),
    ];

    public static IReadOnlyList<SwarmStudioScenario> Templates { get; } =
    [
        Create("Technical article", "article", new(
            "Write a short introduction to Microsoft.Extensions.AI for C# developers. Include a small IChatClient example and explain how to test it offline.",
            "Research IChatClient and offline test doubles.",
            "Draft and revise the introductory article.",
            "What abstraction should the C# example use?",
            "IChatClient provides a common abstraction over different chat providers. A test double can substitute for the provider.",
            "Getting started with Microsoft.Extensions.AI",
            "Inject the client so the application does not depend on a specific provider.",
            "Show a complete method using IChatClient, then explain what an offline test should assert.",
            """
            # Getting started with Microsoft.Extensions.AI

            `IChatClient` gives your C# application a common interface for chat models. Pass a configured client into your service rather than making the service construct a provider.

            ```csharp
            using Microsoft.Extensions.AI;

            static async Task<string> GreetAsync(IChatClient client)
            {
                var reply = await client.GetResponseAsync("Say hello in one sentence.");
                return reply.Text;
            }
            ```

            ## Test it offline

            Pass a fake `IChatClient` that records the incoming messages and returns a fixed `ChatResponse`. Assert that the prompt was sent and that `GreetAsync` returns the assistant's text. This tests your application flow, not a model's answer quality, and requires no network or credentials.
            """)),
        Create("Comparison", "comparison", new(
            "Compare local and cloud-hosted AI models for a .NET application. Explain the main trade-offs and recommend when to use each approach.",
            "Research locality, operations, cost and capacity trade-offs.",
            "Draft and revise a practical local versus cloud comparison.",
            "Which factors matter when choosing where to host a model?",
            "Local hosting can keep inputs on the device; cloud hosting can offer larger models and elastic capacity. Both depend on their configuration and workload.",
            "Local or cloud-hosted models?",
            "Choose the deployment location based on the workload, not just the provider API.",
            "Put the trade-offs in a table and give separate recommendations for offline and bursty workloads.",
            """
            # Local or cloud-hosted models?

            Both approaches can sit behind `IChatClient`. The client abstraction keeps application code consistent, but does not make model capabilities interchangeable.

            | Factor | Local model | Cloud-hosted model |
            | --- | --- | --- |
            | Data and connectivity | Can run offline and keep inputs on the device if the whole pipeline stays local. | Requires connectivity; check region, retention and logging policies. |
            | Latency and capacity | Avoids a network hop, but performance depends on available RAM, GPU and concurrency. | Adds network latency; managed capacity can absorb bursts within quotas. |
            | Cost and operations | Budget for hardware, electricity, model distribution and updates. | Budget for usage, quotas and monitoring; the provider operates the model infrastructure. |
            | Model quality | Device limits may constrain model size or context length. | More model choices may be available; validate tool support and quality for your workload. |

            ## Recommendation

            - **Choose local** for offline or data-local features when representative tests meet your quality and latency needs on target devices.
            - **Choose cloud** for bursty demand or when a managed model meets requirements that device hardware cannot.

            Test with the same representative prompts and measure quality, latency and total cost before committing.
            """)),
        Create("Talk abstract", "talk", new(
            "Create a conference session title and abstract for a 30-minute developer session about building collaborative AI agent swarms with .NET and Microsoft Agent Framework.",
            "Identify one concrete demo and a realistic scope for 30 minutes.",
            "Draft and revise a developer conference session proposal.",
            "What should attendees see agents do together in the demo?",
            "A compact demo can show four .NET agents using a shared Blackboard to delegate, claim, exchange findings and review work.",
            "Agent Swarms in .NET",
            "Show one offline workflow rather than covering multiple providers or deployment.",
            "Give the talk a specific title, name the audience, and add exactly three observable learning objectives.",
            """
            # From One Prompt to a Team: Collaborative Agent Swarms in .NET

            ## Abstract

            In 30 minutes, follow four Microsoft Agent Framework agents as they turn one objective into an approved article. A coordinator delegates research, a writer claims work and asks the researcher a question directly, and a reviewer sends the draft back with a concrete correction. Watch the shared Blackboard and task ownership change as the Swarm runs. The demo uses scripted clients, so we can inspect real tool and message events without depending on live inference.

            ## Target audience

            C# developers comfortable with async methods who want to move beyond single-agent examples. No prior agent framework experience is required.

            ## Learning objectives

            1. Register participating agents and run a Swarm with one objective.
            2. Trace delegation, ownership and direct collaboration through Blackboard events.
            3. Use a scripted chat client to test a draft, review and delivery cycle offline.
            """))
    ];

    private static SwarmStudioScenario Create(string name, string icon, ArticleSwarm.Script script) =>
        new(script.Objective, Agents, request => ArticleSwarm.RunAsync(script, request.OnEvent,
            request.CancellationToken, request.OnModelCall, Speeds.GetValueOrDefault(request.Option ?? "", Speeds["Normal"])))
        {
            TemplateName = name,
            TemplateIcon = icon,
            IsSimulation = true,
            ObjectiveNote = "Simulation uses predefined objectives and scripted agents.",
            Description = "The coordinator splits the objective into tasks. The agents claim or receive work, ask each other questions, "
            + "and revise a draft before the coordinator delivers the result.",
            Options = new SwarmRunOptions("Speed", [.. Speeds.Keys], "Normal"),
        };
}
