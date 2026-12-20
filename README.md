# ElBruno.MAF.Swarm

ElBruno.MAF.Swarm is a lightweight .NET library for collaborative AI agents built with [Microsoft Agent Framework](https://learn.microsoft.com/en-us/agent-framework/). It is an early Phase 1 preview. The code can be packed locally, but the package has not been published to NuGet.

## What is a Swarm?

A Swarm is a group of agents that share a goal and collaborate through a public Blackboard, inspired by [Google Antigravity's Swarm pattern](https://antigravity.google/docs/swarm/). A coordinator can assign tasks directly, or agents can claim open work. Agents can ask each other questions, share findings, and wait for a response without polling a model.

Phase 1 includes static registration, atomic task ownership, concurrent in-process execution, per-agent sessions, and ordered live events. The core has no dependency on a particular model provider.

```mermaid
flowchart LR
    App[Application] -->|Objective| Runtime[Swarm scheduler]
    Runtime -->|Relevant new messages| Agents[Microsoft Agent Framework agents]
    Agents -->|Swarm tools| Board[Shared Blackboard]
    Board -->|Messages and task changes| Runtime
    Runtime -->|Live events and result| App
```

## Quick start

Use the .NET 11 SDK. From the repository root, run the sample and tests:

```powershell
dotnet restore .\ElBruno.MAF.Swarm.slnx
dotnet run --project .\samples\01-HelloSwarm\HelloSwarm.csproj -c Release --no-restore
dotnet test --solution .\ElBruno.MAF.Swarm.slnx -c Release --no-restore
```

HelloSwarm uses scripted model responses with real Agent Framework tool invocation. After restore it needs no API keys, external services, or internet connection. Watch the writer claim a task, wait for research, and revise an article in response to a review.

To use your own agents, reference `src/ElBruno.MAF.Swarm/ElBruno.MAF.Swarm.csproj`. This example accepts a configured, tool-capable `IChatClient`. You can also pass existing `ChatClientAgent` instances to the builder.

The Swarm adds its `swarm_` tools through `ChatClientAgentRunOptions` on each turn. Agent Framework merges them with configured tools and preserves configured instructions; each run creates fresh agent sessions. Reserve the `swarm_` prefix for framework tools. Use a chat client that supports tool calling and let Agent Framework invoke functions, or provide equivalent invocation middleware if you opt out of its defaults. Other `AIAgent` implementations are compatible only if they honor these per-turn options and provide isolated sessions.

```csharp
using ElBruno.MAF.Swarm;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

static async Task<SwarmResult> WriteArticleAsync(IChatClient client, CancellationToken cancellationToken)
{
    var coordinator = new ChatClientAgent(client, instructions:
        "Assign the requested article to writer. When the writing task is complete, submit its result with swarm_finish.");
    var writer = new ChatClientAgent(client, instructions:
        "When assigned a writing task, write the article and use swarm_complete_task with the full text as the result.");

    var swarm = SwarmBuilder.Create()
        .WithCoordinator(coordinator)
        .AddAgent("writer", writer)
        .Build();

    return await swarm.RunAsync("Write a short introduction to AI applications with .NET.",
        evt => Console.WriteLine($"{evt.SequenceNumber}: {evt.Kind} {evt.AgentName}"), cancellationToken);
}
```

Read `result.Status` before using `result.Output`. Success requires final output from the coordinator, no outstanding tasks, and no remaining runnable work. See [the architecture](docs/architecture.md) for tool behavior, limits, and event details.

## Roadmap

Future work may add broader agent integration, dynamic participation, human intervention, a reusable dashboard, replay, telemetry, and Aspire integration. None is required to use the Phase 1 core.

References: [Agent Framework agent runs](https://learn.microsoft.com/en-us/agent-framework/concepts/agents/running-agents), [workflow orchestrations](https://learn.microsoft.com/en-us/agent-framework/workflows/orchestrations/), and [Microsoft.Extensions.AI](https://learn.microsoft.com/en-us/dotnet/ai/microsoft-extensions-ai).

Licensed under the [MIT License](LICENSE).
