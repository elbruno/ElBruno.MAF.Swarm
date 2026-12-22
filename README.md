# ElBruno.MAF.Swarm

[![CI Build](https://github.com/elbruno/ElBruno.MAF.Swarm/actions/workflows/ci.yml/badge.svg)](https://github.com/elbruno/ElBruno.MAF.Swarm/actions/workflows/ci.yml)
[![Core on NuGet](https://img.shields.io/nuget/v/ElBruno.MAF.Swarm.svg?label=Core)](https://www.nuget.org/packages/ElBruno.MAF.Swarm)
[![Dashboard on NuGet](https://img.shields.io/nuget/v/ElBruno.MAF.Swarm.Dashboard.svg?label=Dashboard)](https://www.nuget.org/packages/ElBruno.MAF.Swarm.Dashboard)
[![Downloads](https://img.shields.io/nuget/dt/ElBruno.MAF.Swarm.svg?label=Downloads&color=blue)](https://www.nuget.org/packages/ElBruno.MAF.Swarm)
[![MIT license](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/LICENSE)

**Website:** [ElBruno.MAF.Swarm](https://elbruno.github.io/ElBruno.MAF.Swarm/) · [Interactive Blackboard demo](https://elbruno.github.io/ElBruno.MAF.Swarm/#simulation) · [Architecture](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/docs/architecture.md) · [Core NuGet](https://www.nuget.org/packages/ElBruno.MAF.Swarm) · [Dashboard NuGet](https://www.nuget.org/packages/ElBruno.MAF.Swarm.Dashboard)

Build a team of AI agents in C# with [Microsoft Agent Framework](https://learn.microsoft.com/en-us/agent-framework/). Agents share a Blackboard where they can claim work, ask each other questions and review drafts. [Version 0.1.0](https://github.com/elbruno/ElBruno.MAF.Swarm/releases/tag/v0.1.0) is available on NuGet.

![Swarm Studio Presentation Mode: four bee agents (Coordinator, Researcher, Writer and Reviewer) exchange messages on a shared Live Blackboard while they research, write and review a .NET article.](https://raw.githubusercontent.com/elbruno/ElBruno.MAF.Swarm/main/docs/images/swarm-studio.gif)

**Watch the Writer and Reviewer.** The Reviewer asks for a concrete example. The Writer revises the draft and sends it back through the Blackboard. Agents talk to each other directly; the Coordinator can follow the exchange without forwarding either message.

The animation is a scripted offline simulation running on the actual Swarm runtime: real Agent Framework agents and tools, with scripted model responses instead of live inference.

[Swarm Studio](#swarm-studio) · [Samples](#samples) · [Quick start](#quick-start) · [Microsoft Foundry](#run-with-microsoft-foundry) · [Limitations](#current-limitations)

## What is a Swarm?

A **Swarm** is a group of agents working toward a shared goal, inspired by [Google Antigravity's Swarm pattern](https://antigravity.google/docs/swarm/). Each run has its own in-memory **Blackboard**: a shared record of public messages, artifacts and task state that every agent can read.

- **Hybrid autonomy.** A coordinator can assign a task to a specific agent or leave it open for anyone to claim.
- **Direct communication.** Agents address messages to each other through the Blackboard. The coordinator does not need to relay them, and messages stay visible on the shared board.
- **Event-driven activation.** Addressing a message to an agent tells the scheduler who may need a turn. Waiting agents make no model calls.
- **Atomic task ownership.** When several agents try to claim the same task, only one succeeds, and only the owner can complete it.
- **Provider-independent.** The core does not depend on Azure, Aspire, Blazor, or any particular model provider. Agents can use any tool-capable `IChatClient` through Agent Framework's `ChatClientAgent`.

The current implementation supports static registration, concurrent in-process execution, per-agent sessions, and ordered live events.

```mermaid
flowchart LR
    App[Application] -->|Objective| Runtime[Swarm scheduler]
    Runtime -->|Relevant new messages| Agents[Microsoft Agent Framework agents]
    Agents -->|Swarm tools| Board[Shared Blackboard]
    Board -->|Messages and task changes| Runtime
    Runtime -->|Live events and result| App
```

## Samples

| Sample | What it shows | Azure credentials |
| --- | --- | --- |
| [01-HelloSwarm](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/01-HelloSwarm) | Offline console collaboration through the Blackboard. Scripted model responses, no model provider required. | Not required |
| [02-FoundrySwarm](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/02-FoundrySwarm) | Four agents running live on Microsoft Foundry with `AzureCliCredential`, real model usage and per-agent telemetry. | Required |
| [03-SwarmStudio](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/03-SwarmStudio) | Blazor Playground with scripted Simulation and opt-in Microsoft Foundry execution, launched with Aspire or directly. | Live only |

## Installation

Install [the core](https://www.nuget.org/packages/ElBruno.MAF.Swarm/0.1.0) or [the Blazor Dashboard](https://www.nuget.org/packages/ElBruno.MAF.Swarm.Dashboard/0.1.0) in your project. Both packages target .NET 10 and .NET 11:

```shell
dotnet add package ElBruno.MAF.Swarm --version 0.1.0
dotnet add package ElBruno.MAF.Swarm.Dashboard --version 0.1.0
```

The Dashboard includes the core as a dependency, so a Blazor host only needs the second command. See the [Dashboard package README](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/src/ElBruno.MAF.Swarm.Dashboard/README.md) for registration and static assets.

## Quick start

The samples target .NET 11. With the .NET 11 SDK, run [HelloSwarm](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/01-HelloSwarm) from the repository root:

```powershell
dotnet restore .\ElBruno.MAF.Swarm.slnx
dotnet run --project .\samples\01-HelloSwarm\HelloSwarm.csproj -c Release --no-restore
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

HelloSwarm is the offline introduction. [FoundrySwarm](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/02-FoundrySwarm) runs the article scenario with four real agents sharing one Microsoft Foundry model deployment. Use an existing deployment that supports the **Responses API with function calling** and an account authorized to run inference in the project. The sample connects through `Azure.AI.Projects` (`AIProjectClient` and its project-scoped Responses client) and uses only `AzureCliCredential`. It does not sign in for you.

From the repository root:

```powershell
az login
dotnet run --file .\setup.cs
dotnet run --project .\samples\02-FoundrySwarm\FoundrySwarm.csproj
```

`setup.cs` is the single local configuration entry point for every sample. It asks for the Foundry **project endpoint**, `https://<resource>.services.ai.azure.com/api/projects/<project>`, and the deployment name shown in Foundry (not the model name, unless they match). Press Enter to keep a current value. Values are stored in .NET User Secrets under the shared id `ElBruno.MAF.Swarm-Development`; `setup.cs` does not connect to Azure. It also offers an optional, Development-only **Observability** switch that lets Swarm Studio export prompts and responses to Aspire; it is disabled unless you answer Y (see [Swarm Studio traces](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/03-SwarmStudio#capture-prompts-and-responses-development-only)).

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

[Swarm Studio](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/03-SwarmStudio) visualizes a real Swarm run as it happens. Simulation is the default and needs no AI service or credentials. Select Microsoft Foundry to opt in to live execution using the same project settings as the [console sample](#run-with-microsoft-foundry). Live runs start only when you press Run and may incur Azure charges.

### Playground

Playground is the sample's default tab. Choose **Technical article**, **Comparison**, or **Talk abstract**. Each has a fixed objective and reviewed result in Simulation. In Microsoft Foundry, edit or restore the template prompt, or choose **Custom**. A Custom draft prepared in Simulation carries over to Foundry; it cannot start a scripted run. Read, expand or copy the accepted Markdown, or open the conversation in Developer. All three tabs share one run.

### Presentation Mode

Presentation Mode places the bee agents around a large Live Blackboard. Active agents are highlighted, the latest message route is animated between sender and recipient, and every message shows its mentions, kind and linked task. It is designed for talks, educational demos and videos.

![Swarm Studio Presentation Mode during a run: the Coordinator, Researcher and Writer are running while the Reviewer waits, animated routes connect agents to the Live Blackboard, and the board shows task, question, finding and completion messages with agent mentions.](https://raw.githubusercontent.com/elbruno/ElBruno.MAF.Swarm/main/docs/images/swarm-studio-presentation.png)

### Developer Mode

Developer Mode shows the agent graph around a central Blackboard, the live messages, tasks with their owners, an inspector for the selected agent or message, a per-agent execution activity timeline, and run telemetry.

![Swarm Studio Developer Mode during a run: the agent graph with the Writer sending an artifact to the Reviewer through the central Blackboard, live Blackboard messages, a task list with owners, the Inspector showing the Writer's details, the execution activity timeline and the telemetry bar.](https://raw.githubusercontent.com/elbruno/ElBruno.MAF.Swarm/main/docs/images/swarm-studio-developer.png)

### Run Swarm Studio

Requirements: the .NET 11 SDK, the [Aspire CLI](https://aspire.dev/get-started/install-cli/), and a trusted development certificate (`dotnet dev-certs https --trust`). From the repository root:

```powershell
aspire run
```

Open the `swarmstudio` endpoint from the Aspire dashboard, choose a template, and press **Run**.

- Switching modes keeps the current run. **Stop** cancels the run and keeps what happened; **Reset** clears it without changing the template. Choosing a different template also clears the previous result and telemetry.
- **Speed** sets the simulated model delay per call: Fast (250 ms), Normal (1200 ms), or Slow (2500 ms). The delay lives in the sample's scripted chat client, not in the core.
- Long document-like messages, such as the article drafts, appear as compact previews with **View**, **Expand**, and **Copy**. The final output and documents open in a dialog with a formatted **Preview** and the original **Markdown**.
- Keyboard shortcuts: **F** toggles browser full screen (also available as the **Full screen** button) and **D** switches between Presentation and Developer mode. Shortcuts are ignored while typing in a field.
- The toolbar theme buttons switch between **Light**, **Dark** and **System** without interrupting a run. The sample starts in Light and remembers your choice in the browser.

The Dashboard combines Core events with host-reported model metrics. Simulation labels scripted calls and shows tokens as N/A. Live telemetry reports logical calls and available provider-reported input, output, total and cached input tokens, including the cached share of input when the provider reports it (not a cost saving). The Developer Inspector breaks usage and model-call time down by agent. The live Researcher uses the model's existing knowledge; it does not browse the web.

### Use the Dashboard in your app

The dashboard is the reusable Razor Class Library `ElBruno.MAF.Swarm.Dashboard`. A host registers it, links its stylesheet, and describes a scenario:

```csharp
builder.Services.AddSwarmDashboard();
```

```razor
<link rel="stylesheet" href="@Assets["_content/ElBruno.MAF.Swarm.Dashboard/swarm-dashboard.css"]" />
<SwarmStudioDashboard Scenario="MyScenario.Definition" />
```

A `SwarmStudioScenario` provides the objective, agent profiles (display name, role, and optional avatar URL), and a delegate that runs the Swarm and forwards its events. Agents without an avatar use `SwarmDashboardImages.DefaultBee`. On current source, pass `Scenarios="MyTemplates"` to opt in to Playground. See [Dashboard hosting and templates](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/src/ElBruno.MAF.Swarm.Dashboard/README.md#offer-playground-templates).

## Current limitations

Agents are registered before a run. Execution is bounded to one process, with no distributed scheduling, durable Blackboard, or run replay. In Swarm Studio, the scenario fixes the objective, runs are scoped to a browser circuit, model calls are counted for the whole run, and there is no pause or step-through.

Swarm Studio ships an offline simulation. The separate FoundrySwarm console sample runs live inference only when explicitly configured and started.

## Related Blog Posts

- [🐝 What Happens When AI Agents Start Talking to Each Other?](https://brunocapuano.wordpress.com/2026/12/21/ai-agent-swarm-dotnet-microsoft-agent-framework/)
- [#DotNet – Fixing "Missing required parameter: model" with Microsoft Foundry and Microsoft.Extensions.AI](https://brunocapuano.wordpress.com/2026/12/19/dotnet-fixing-missing-required-parameter-model-with-microsoft-foundry-and-microsoft-extensions-ai/)

## Developer resources

See the [contributor guide](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/CONTRIBUTING.md) to build from source and check local packages.

References: [Agent Framework agent runs](https://learn.microsoft.com/en-us/agent-framework/concepts/agents/running-agents), [workflow orchestrations](https://learn.microsoft.com/en-us/agent-framework/workflows/orchestrations/), and [Microsoft.Extensions.AI](https://learn.microsoft.com/en-us/dotnet/ai/microsoft-extensions-ai).

Licensed under the [MIT License](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/LICENSE).
