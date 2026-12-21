# ElBruno.MAF.Swarm

ElBruno.MAF.Swarm is a lightweight .NET library for collaborative AI agents built with [Microsoft Agent Framework](https://learn.microsoft.com/en-us/agent-framework/). Version `0.1.0` is being prepared as the first public release. The packages can be built locally but are not yet published to NuGet.

## What is a Swarm?

A Swarm is a group of agents that share a goal and collaborate through a public Blackboard, inspired by [Google Antigravity's Swarm pattern](https://antigravity.google/docs/swarm/). A coordinator can assign tasks directly, or agents can claim open work. Agents can ask each other questions, share findings, and wait for a response without polling a model.

The Blackboard is an in-memory record of public messages, artifacts, and task state for one run. Agents can send messages to named recipients through it, not just through the coordinator; directed messages inform routing without hiding those messages from the host's public event stream. This is **hybrid autonomy**: coordinators can assign work explicitly, and agents can take the initiative by atomically claiming open tasks.

The current implementation supports static registration, concurrent in-process execution, per-agent sessions, and ordered live events. The core does not depend on Azure, Aspire, Blazor, or any particular model provider.

```mermaid
flowchart LR
    App[Application] -->|Objective| Runtime[Swarm scheduler]
    Runtime -->|Relevant new messages| Agents[Microsoft Agent Framework agents]
    Agents -->|Swarm tools| Board[Shared Blackboard]
    Board -->|Messages and task changes| Runtime
    Runtime -->|Live events and result| App
```

## Installation

Both libraries target .NET 10 and .NET 11. When `0.1.0` is published, install the core or the Dashboard as needed:

```shell
dotnet add package ElBruno.MAF.Swarm --version 0.1.0
dotnet add package ElBruno.MAF.Swarm.Dashboard --version 0.1.0
```

The Dashboard includes the core as a dependency, so a Blazor host only needs the second command. See the [Dashboard package README](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/src/ElBruno.MAF.Swarm.Dashboard/README.md) for registration and static assets. To try the packages before publication, build and test them from a local feed using the [release checklist](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/docs/releasing.md).

## Quick start

Use the .NET 11 SDK. From the repository root, run the sample and tests:

```powershell
dotnet restore .\ElBruno.MAF.Swarm.slnx
dotnet run --project .\samples\01-HelloSwarm\HelloSwarm.csproj -c Release --no-restore
dotnet test --solution .\ElBruno.MAF.Swarm.slnx -c Release --no-restore
```

HelloSwarm uses scripted model responses with real Agent Framework tool invocation. After restore it needs no API keys, external services, or internet connection. Watch the writer claim a task, wait for research, and revise an article in response to a review.

To use your own agents, reference the core package or `src/ElBruno.MAF.Swarm/ElBruno.MAF.Swarm.csproj` from source. Call the example below with your configured, tool-capable `IChatClient`. You can also pass existing `ChatClientAgent` instances to the builder.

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

Read `result.Status` before using `result.Output`. Success requires final output from the coordinator, no outstanding tasks, and no remaining runnable work. See [the architecture](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/docs/architecture.md) for tool behavior, limits, and event details.

## Run with Microsoft Foundry

HelloSwarm is the offline introduction. FoundrySwarm runs the article scenario with four real agents sharing one Microsoft Foundry model deployment. Use an existing deployment that supports the **Responses API with function calling** and an account authorized to run inference in the project. The sample connects through `Azure.AI.Projects` (`AIProjectClient` and its project-scoped Responses client) and uses only `AzureCliCredential`. It does not sign in for you.

From the repository root:

```powershell
az login
dotnet run --file .\setup.cs
dotnet run --project .\samples\02-FoundrySwarm\FoundrySwarm.csproj
```

`setup.cs` is the single local configuration entry point for every sample. It asks for the Foundry **project endpoint**, `https://<resource>.services.ai.azure.com/api/projects/<project>`, and the deployment name shown in Foundry (not the model name, unless they match). Press Enter to keep a current value. Values are stored in .NET User Secrets under the shared id `ElBruno.MAF.Swarm-Development`; `setup.cs` does not connect to Azure.

Optionally, set the same values manually:

```powershell
dotnet user-secrets set "Foundry:Endpoint" "<project-endpoint>" --id ElBruno.MAF.Swarm-Development
dotnet user-secrets set "Foundry:Deployment" "<deployment>" --id ElBruno.MAF.Swarm-Development
```

Pass a quoted article request after `--` to override the default topic. Add `--verbose` to print one line per model call (agent, call number, input and output tokens, duration); it is never part of the objective:

```powershell
dotnet run --project .\samples\02-FoundrySwarm\FoundrySwarm.csproj -- --verbose
```

After the run, the sample prints the aggregate summary and a per-agent table with turns, model calls, Blackboard tool invocations, input, output and total tokens, and model time. An agent **turn** is one Swarm activation; during a turn the model may request tools, and each follow-up request is another **model call**, so calls are usually higher than turns. Calls exclude SDK HTTP retries. Token counts come only from provider responses and show N/A when not reported; the sample checks that per-agent totals match the Swarm-reported total.

Press Ctrl+C to stop the run. Cancellation and the timeout return promptly even if the external provider has not finished its current request.

The samples write UTF-8. If redirected output (for example `| Tee-Object`) shows characters such as `ΓÇÖ` instead of `’`, PowerShell is decoding the output with a legacy code page. Fix it for the current session only:

```powershell
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new()
```

## Swarm Studio

Swarm Studio is a Blazor dashboard, launched with Aspire, that visualizes a real Swarm run as it happens. The sample runs the same scripted HelloSwarm scenario offline, so it needs no AI service or credentials.

Requirements: the .NET 11 SDK, the [Aspire CLI](https://aspire.dev/get-started/install-cli/), and a trusted development certificate (`dotnet dev-certs https --trust`). From the repository root:

```powershell
aspire run
```

Open the `swarmstudio` endpoint from the Aspire dashboard and press **Run**.

- **Presentation** mode places the bee agents around a large Live Blackboard, highlights active agents, and draws the latest message route. It is designed for talks and live demos.
- **Developer** mode shows the agent graph, Blackboard, an inspector for the selected agent or message, tasks with owners, and a per-agent execution activity strip.
- Switching modes keeps the current run. **Stop** cancels the run and keeps what happened; **Reset** clears it.
- **Speed** sets the simulated model delay per call: Fast (250 ms), Normal (1200 ms), or Slow (2500 ms). The delay lives in the sample's scripted chat client, not in the core.
- Long document-like messages, such as the article drafts, appear as compact previews with **View**, **Expand**, and **Copy**. The final output and documents open in a dialog with a formatted **Preview** and the original **Markdown**.
- Keyboard shortcuts: **F** toggles browser full screen (also available as the **Full screen** button) and **D** switches between Presentation and Developer mode. Shortcuts are ignored while typing in a field.

Everything shown comes from `SwarmEvent` values emitted by the core. Telemetry reports agents, turns, messages, tasks, tool calls, and simulated model calls; tokens show N/A because scripted clients report no usage.

The dashboard is the reusable Razor Class Library `ElBruno.MAF.Swarm.Dashboard`. A host registers it, links its stylesheet, and describes a scenario:

```csharp
builder.Services.AddSwarmDashboard();
```

```razor
<link rel="stylesheet" href="@Assets["_content/ElBruno.MAF.Swarm.Dashboard/swarm-dashboard.css"]" />
<SwarmStudioDashboard Scenario="MyScenario.Definition" />
```

A `SwarmStudioScenario` provides the objective, agent profiles (display name, role, and optional avatar URL), and a delegate that runs the Swarm and forwards its events. Agents without an avatar use `SwarmDashboardImages.DefaultBee`. See `samples/03-SwarmStudio/SwarmStudio.Web/HelloSwarmScenario.cs`.

## Current limitations

Agents are registered before a run. Execution is bounded to one process, with no distributed scheduling, durable Blackboard, or run replay. In Swarm Studio, the scenario fixes the objective, runs are scoped to a browser circuit, model calls are counted for the whole run, and there is no pause or step-through.

Swarm Studio ships an offline simulation. The separate FoundrySwarm console sample runs live inference only when explicitly configured and started.

## Related Blog Posts

- [.NET – Fixing Missing Required Parameter Model with Microsoft Foundry and Microsoft.Extensions.AI](https://brunocapuano.wordpress.com/2026/12/19/dotnet-fixing-missing-required-parameter-model-with-microsoft-foundry-and-microsoft-extensions-ai/)

## Roadmap

Future work may add broader agent integration, dynamic participation, human intervention, live model scenarios in Swarm Studio, replay, and OpenTelemetry. None is required to use the core library, which stays independent of Aspire, ASP.NET Core, and Blazor.

References: [Agent Framework agent runs](https://learn.microsoft.com/en-us/agent-framework/concepts/agents/running-agents), [workflow orchestrations](https://learn.microsoft.com/en-us/agent-framework/workflows/orchestrations/), and [Microsoft.Extensions.AI](https://learn.microsoft.com/en-us/dotnet/ai/microsoft-extensions-ai).

Licensed under the [MIT License](LICENSE).
