# ElBruno.MAF.Swarm

[![CI Build](https://github.com/elbruno/ElBruno.MAF.Swarm/actions/workflows/ci.yml/badge.svg)](https://github.com/elbruno/ElBruno.MAF.Swarm/actions/workflows/ci.yml)
[![Core on NuGet](https://img.shields.io/nuget/v/ElBruno.MAF.Swarm.svg?label=Core)](https://www.nuget.org/packages/ElBruno.MAF.Swarm)
[![Dashboard on NuGet](https://img.shields.io/nuget/v/ElBruno.MAF.Swarm.Dashboard.svg?label=Dashboard)](https://www.nuget.org/packages/ElBruno.MAF.Swarm.Dashboard)
[![Downloads](https://img.shields.io/nuget/dt/ElBruno.MAF.Swarm.svg?label=Downloads&color=blue)](https://www.nuget.org/packages/ElBruno.MAF.Swarm)
[![MIT license](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/LICENSE)

**Website:** [ElBruno.MAF.Swarm](https://elbruno.github.io/ElBruno.MAF.Swarm/) · [Interactive Blackboard demo](https://elbruno.github.io/ElBruno.MAF.Swarm/#simulation) · [Architecture](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/docs/architecture.md) · [Core NuGet](https://www.nuget.org/packages/ElBruno.MAF.Swarm) · [Dashboard NuGet](https://www.nuget.org/packages/ElBruno.MAF.Swarm.Dashboard)

Build a team of AI agents in C# with [Microsoft Agent Framework](https://learn.microsoft.com/en-us/agent-framework/). Agents share a Blackboard where they can claim work, ask each other questions and review drafts. [Version 0.2.0](https://github.com/elbruno/ElBruno.MAF.Swarm/releases/tag/v0.2.0) is available on NuGet.

![Swarm Studio Presentation Mode: four bee agents (Coordinator, Researcher, Writer and Reviewer) exchange messages on a shared Live Blackboard while they research, write and review a .NET article.](https://raw.githubusercontent.com/elbruno/ElBruno.MAF.Swarm/main/docs/images/swarm-studio.gif)

**Watch the Writer and Reviewer.** The Reviewer asks for a concrete example. The Writer revises the draft and sends it back through the Blackboard. Agents talk to each other directly; the Coordinator can follow the exchange without forwarding either message.

The animation above is an earlier offline demo. The [current Studio screenshots](#presentation-mode) show real Foundry execution with private labels masked. The [browser simulation](https://elbruno.github.io/ElBruno.MAF.Swarm/#simulation) still works without credentials.

[Swarm Studio](#swarm-studio) · [Samples](#samples) · [Quick start](#quick-start) · [Microsoft Foundry](#run-with-microsoft-foundry) · [Limitations](#current-limitations)

## What is a Swarm?

A **Swarm** is a group of agents working toward a shared goal, inspired by [Google Antigravity's Swarm pattern](https://antigravity.google/docs/swarm/). Each run has its own in-memory **Blackboard**: a shared record of public messages, artifacts and task state that every agent can read.

- **Hybrid autonomy.** A coordinator can assign a task to a specific agent or leave it open for anyone to claim.
- **Direct communication.** Agents address messages to each other through the Blackboard. The coordinator does not need to relay them, and messages stay visible on the shared board.
- **Event-driven activation.** Addressing a message to an agent tells the scheduler who may need a turn. Waiting agents make no model calls.
- **Atomic task ownership.** When several agents try to claim the same task, only one succeeds, and only the owner can complete it.
- **Provider-independent.** The core does not depend on Azure, Aspire, Blazor, or any particular model provider. Agents can use any tool-capable `IChatClient` through Agent Framework's `ChatClientAgent`.

Core schedules registered agents in one process with per-agent sessions and ordered events. The 0.2.0 packages add Core tracing and reusable Dashboard features listed in the [changelog](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/CHANGELOG.md#020-2026-12-28). Distributed hosting and the independent observer remain part of the Studio **source sample**, not installed services.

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
| [01-HelloSwarm](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/01-HelloSwarm) | The smallest real Swarm: a coordinator and two model-backed workers collaborating through the Blackboard in one short console program. | Required |
| [02-FoundrySwarm](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/02-FoundrySwarm) | Four agents with execution limits, provider diagnostics, real model usage and per-agent telemetry. | Required |
| [03-SwarmStudio](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/03-SwarmStudio) | Web hosts the Coordinator and authoritative Blackboard. Researcher, Writer and Reviewer run as separate ASP.NET Core services. Follow their collaboration in the Playground and Aspire traces. | Azure CLI by default, or a Foundry API key; the UI opens without either |
| [04-CollaborativeAgents](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/04-CollaborativeAgents) | A package-based three-agent console sample: the Researcher sends a Finding to the Writer, and the Coordinator accepts the completed result. | Required |

All samples use an existing Microsoft Foundry deployment and use `AzureCliCredential` by default. Swarm Studio can instead use its optional Aspire API-key secret. No sample falls back to scripted responses.

## Installation

Install [the core](https://www.nuget.org/packages/ElBruno.MAF.Swarm/0.2.0) or [the Blazor Dashboard](https://www.nuget.org/packages/ElBruno.MAF.Swarm.Dashboard/0.2.0) in your project. Both packages target .NET 10 and .NET 11:

```shell
dotnet add package ElBruno.MAF.Swarm --version 0.2.0
dotnet add package ElBruno.MAF.Swarm.Dashboard --version 0.2.0
```

The Dashboard includes the core as a dependency, so a Blazor host only needs the second command. See the [Dashboard package README](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/src/ElBruno.MAF.Swarm.Dashboard/README.md) for registration and static assets.

## Quick start

For [Swarm Studio](#run-swarm-studio), install the .NET 11 SDK and Aspire CLI, trust the development certificate and run these commands from the repository root:

```powershell
dotnet .\setup.cs
aspire run
```

Enter your Foundry project endpoint and deployment name. At the hidden Studio API key prompt, press Enter on a new machine to use `AzureCliCredential` (`az login` if needed), or enter a resource key. Leave sensitive telemetry off unless you need it. Setup and startup do not call a model. Pressing **Run** uses your Azure resources.

For the **console samples**, use the [Azure CLI](https://learn.microsoft.com/en-us/cli/azure/install-azure-cli) even if Studio has a key. All samples require an existing Microsoft Foundry deployment supporting the **Responses API with function calling**. After setup, run HelloSwarm from the repository root:

```powershell
az login
dotnet run --project .\samples\01-HelloSwarm\HelloSwarm.csproj
```

[HelloSwarm](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/01-HelloSwarm) creates one `IChatClient` for your deployment, registers a coordinator, a researcher and a writer as `ChatClientAgent` instances, and prints each Blackboard message as the models decide what to do. Pass your own objective after `--`. Without configuration it stops before calling any model and tells you how to configure it. Each run uses your Azure resources and may incur charges.

The three Foundry console samples use the same standard .NET User Secrets store. `setup.cs` writes `Foundry:Endpoint` and `Foundry:Deployment` there; each sample explicitly loads User Secrets before environment variables, so environment variables take precedence. User Secrets are for local development and are not encrypted or intended for production secret storage.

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

## Execution recording

The optional `ElBruno.MAF.Swarm.Recording` project captures a completed Swarm execution in memory. It is opt-in and does not change Core scheduling or create model calls:

```csharp
using ElBruno.MAF.Swarm.Recording;

var recorder = new SwarmRecorder(new SwarmRecordingOptions
{
    Mode = SwarmRecordingMode.IncludeContent
});
var recording = recorder.Begin("Write a short introduction.");

var result = await swarm.RunAsync(
    "Write a short introduction.",
    recording.Observe,
    cancellationToken);
recording.Complete(result);

SwarmRecording snapshot = recording.Snapshot();
string json = snapshot.ToJson();
```

Recording modes are `Disabled` (the default), `MetadataOnly`, and `IncludeContent`. `MetadataOnly` excludes objective text, message and generated response content, final output and tool user content. `IncludeContent` captures explicitly supported observable application content. Authentication data, API keys, secrets, connection strings, raw environment values, private reasoning and raw HTTP objects are never captured. User-provided observable text can still contain sensitive information.

The serialized recording includes a schema version, ordered events, elapsed times, agent and task state, final status and available metrics.

To persist a recording locally, use `JsonSwarmRecordingStore`:

```csharp
using ElBruno.MAF.Swarm.Recording;

var store = new JsonSwarmRecordingStore();
await store.SaveAsync(snapshot, cancellationToken);

var recordings = await store.ListAsync(cancellationToken);
SwarmRecording loaded = await store.LoadAsync(snapshot.Metadata.RecordingId, cancellationToken);
await store.DeleteAsync(snapshot.Metadata.RecordingId, cancellationToken);
```

The default directory is `%LOCALAPPDATA%\ElBruno.MAF.Swarm\Recordings\` on Windows. Linux and macOS use their platform local application data location. Pass a custom directory to `new JsonSwarmRecordingStore(directoryPath)`.

The store writes one UTF-8 JSON file per recording with schema version 1. It validates recordings, refuses duplicate identifiers and atomic temporary-file publication. Invalid or unsupported recordings return explicit validation errors. Malformed files do not prevent valid recordings from being listed.

Local JSON files are plaintext. MetadataOnly recordings remain free of objective and generated content. IncludeContent recordings preserve permitted observable content and may contain sensitive user-provided text.

## Swarm Studio Execution History

The Playground provides Recording Off, Metadata Only and Full Recording choices. Recording stays opt-in and is frozen while a run is active. Opted-in executions are saved automatically after completion, cancellation or failure.

The History entry lists local recordings newest first. Open a recording for a read-only execution summary, agent states, Blackboard messages, tasks and telemetry. MetadataOnly recordings explain that message content and generated responses were not recorded.

History is available without Foundry credentials or Azure CLI authentication. It never creates a model client or starts a live run. Delete uses an explicit confirmation and removes only the selected local recording.

Import/export and replay are not implemented yet.

History is restricted to loopback access in the local Studio host. Remote clients and the independent Observer cannot browse or delete local recordings. Set `ELBRUNO_MAF_SWARM_RECORDINGS` only for isolated local validation or testing to override the default platform recording directory.

## Run with Microsoft Foundry

HelloSwarm is the minimal introduction. [FoundrySwarm](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/02-FoundrySwarm) runs the article scenario with four real agents sharing one Microsoft Foundry model deployment. Use an existing deployment that supports the **Responses API with function calling** and an account authorized to run inference in the project. The sample connects through `Azure.AI.Projects` (`AIProjectClient` and its project-scoped Responses client) and uses only `AzureCliCredential`. It does not sign in for you.

From the repository root:

```powershell
az login
dotnet .\setup.cs
dotnet run --project .\samples\02-FoundrySwarm\FoundrySwarm.csproj
```

`dotnet .\setup.cs` and `dotnet run --file .\setup.cs` open the same local wizard. It reports whether the endpoint and deployment are configured without displaying their values, shows the optional Studio API key status (never its value), and displays the current sensitive-telemetry setting. Enter keeps each value. The wizard configures both the shared console User Secrets store and the Swarm Studio AppHost's native parameters, and does not connect to Azure.

The console samples read `Foundry:Endpoint` and `Foundry:Deployment` from .NET User Secrets. Swarm Studio reads `Parameters:foundryEndpoint`, `Parameters:foundryDeployment` and its optional `Parameters:foundryApiKey` from the AppHost's own User Secrets store. Aspire passes those values only to inference resources; the key is a secret parameter. The Observer receives no model credentials.

For manual configuration, use the standard CLI with generic example values:

```powershell
$env:Foundry__Endpoint = 'https://<resource>.services.ai.azure.com/api/projects/<project>'
$env:Foundry__Deployment = '<deployment-name>'
$env:Parameters__foundryEndpoint = 'https://<resource>.services.ai.azure.com/api/projects/<project>'
$env:Parameters__foundryDeployment = '<deployment-name>'
$env:Observability__EnableSensitiveData = 'false'
dotnet user-secrets set "Foundry:Endpoint" "https://<resource>.services.ai.azure.com/api/projects/<project>" --project .\samples\04-CollaborativeAgents\CollaborativeAgents.csproj
dotnet user-secrets set "Foundry:Deployment" "<deployment-name>" --project .\samples\04-CollaborativeAgents\CollaborativeAgents.csproj
dotnet user-secrets set "Parameters:foundryEndpoint" "https://<resource>.services.ai.azure.com/api/projects/<project>" --project .\samples\03-SwarmStudio\SwarmStudio.AppHost\SwarmStudio.AppHost.csproj
dotnet user-secrets set "Parameters:foundryDeployment" "<deployment-name>" --project .\samples\03-SwarmStudio\SwarmStudio.AppHost\SwarmStudio.AppHost.csproj
```

The AppHost's existing User Secrets ID is preserved. To migrate prior local settings, run `dotnet .\setup.cs --migrate`. The migration reads `appsettings.Local.json` and the previous User Secrets store, writes missing values to the standard stores, preserves existing target values and stops with the conflicting source names if non-secret values differ. It does not print the conflicting values or change legacy sources. The applications no longer read `appsettings.Local.json`.

The console samples use `AzureCliCredential` only. Studio defaults to the same Azure CLI sign-in but can use a resource API key instead. `dotnet .\setup.cs --verify` checks both stores, Azure CLI authentication and project deployment metadata without invoking a model. It does not test model inference authorization or the optional Studio key.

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

[Swarm Studio](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/03-SwarmStudio) visualizes a real Swarm run as it happens. Its four agents run on your Microsoft Foundry deployment with the same project settings as the [console sample](#run-with-microsoft-foundry). The toolbar shows the provider and deployment. By default, authentication uses `AzureCliCredential`; an optional Aspire secret can select Foundry API-key authentication instead. Without model configuration, Studio still opens so you can explore it and prepare objectives, but **Run** stays disabled and Studio shows the setup commands. Runs start only when you press Run and may incur Azure charges.

### Playground

Playground is the sample's default tab. **Technical article**, **Comparison** and **Talk abstract** are editable starting objectives; they contain no predefined answers. Edit a template or restore it, or choose **Custom** to start from a blank prompt. The models decide how the agents collaborate, so the messages and number of turns differ between runs. Read, expand or copy the accepted Markdown, or open the conversation in Developer. All three tabs share one run.

### Presentation Mode

Presentation Mode places the bee agents around a large Live Blackboard. Active agents are highlighted, the latest message route is animated between sender and recipient, and every message shows its mentions, kind and linked task. It is designed for talks, educational demos and videos.

![Presentation: the in-process Coordinator assigns research and opens a task on the shared Blackboard for the remote team.](https://elbruno.github.io/ElBruno.MAF.Swarm/assets/studio/distributed-presentation.webp)

### Developer Mode

Developer Mode shows the agent graph around a central Blackboard, the live messages, tasks with their owners, an inspector for the selected agent or message, a per-agent execution activity timeline, and run telemetry.

Select an agent to see where it runs, its logical service, configured deployment and provider. The Coordinator runs in Web but still calls a cloud model. A deployment alias is not a model revision. **Copy trace ID** lets you match a traced run in Aspire without sharing a dashboard sign-in URL.

![Developer: the Reviewer Inspector shows a remote service alongside the graph, tasks and timeline.](https://elbruno.github.io/ElBruno.MAF.Swarm/assets/studio/distributed-developer.webp)

### Run Swarm Studio

Requirements: the .NET 11 SDK, the [Aspire CLI](https://aspire.dev/get-started/install-cli/), and a trusted development certificate (`dotnet dev-certs https --trust`). From the repository root:

```powershell
dotnet .\setup.cs
aspire run
```

At the hidden prompt, Enter or whitespace keeps the current key setting. Type a new key to set or replace it, or `REMOVE` to delete the stored key. The environment override `Parameters__foundryApiKey` takes precedence over the AppHost secret `Parameters:foundryApiKey`, even after removal. Setup reports the effective Studio authentication mode, never the key.

- **No effective key** (unset, empty or whitespace): `AzureCliCredential` and project-level Responses. Run `az login` if needed.
- **Nonblank effective key:** resource-level Responses, not project features. A rejected key fails without a CLI fallback.

`--studio-key` and `--remove-studio-key` remain [optional shortcuts](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/03-SwarmStudio#manage-the-optional-studio-key). Never put a key in chat or command arguments. Restart the AppHost after changes.

Look for four healthy inference resources: `swarmstudio`, `researcher`, `writer` and `reviewer`. Open `swarmstudio` for the embedded Dashboard. Press **Run** only when you want paid inference.

Aspire also starts a fifth app, the [read-only observer](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/03-SwarmStudio#independent-observer). For viewer access, set `$env:Parameters__observerPassword = Read-Host 'Separate viewer password (16+ characters)' -MaskInput` before `aspire run` in PowerShell 7. Sign in to **observer** as `viewer` with that password. Without it, viewer access stays locked.

Use **Application** and **Run** to follow one execution at a time. **Refresh** lists new runs without replacing your selection. Aspire configures one producer by default. [Configure more applications](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/03-SwarmStudio#observe-multiple-applications) with separate read credentials and pinned loopback HTTPS origins. Each producer retains up to four projections in memory. Reconnection takes a fresh snapshot of the same run. The observer needs no Foundry credentials, hides content by default and cannot start, stop or reset runs. This is a trusted local source sample. Installing the NuGet packages does not expose monitoring endpoints.

- Switching tabs, templates or themes keeps the current run and never calls a model. In the embedded Dashboard, **Stop** cancels the run and keeps what happened; **Reset** clears the run and its telemetry and keeps your prompt.
- Long document-like messages, such as the article drafts, appear as compact previews with **View**, **Expand**, and **Copy**. The final output and documents open in a dialog with a formatted **Preview** and the original **Markdown**.
- Keyboard shortcuts: **F** toggles browser full screen (also available as the **Full screen** button) and **D** switches between Presentation and Developer mode. Shortcuts are ignored while typing in a field.
- The toolbar theme buttons switch between **Light**, **Dark** and **System** without interrupting a run. The sample starts in Light and remembers your choice in the browser.

The Dashboard combines Core events with host-reported model metrics. Telemetry reports logical calls and available provider-reported input, output, total and cached input tokens, including the cached share of input when the provider reports it (not a cost saving). The Developer Inspector breaks usage and model-call time down by agent. The Researcher uses the model's existing knowledge; it does not browse the web.

### Use the Dashboard in your app

The dashboard is the reusable Razor Class Library `ElBruno.MAF.Swarm.Dashboard`. A host registers it, links its stylesheet, and describes a scenario:

```csharp
builder.Services.AddSwarmDashboard();
```

```razor
<link rel="stylesheet" href="@Assets["_content/ElBruno.MAF.Swarm.Dashboard/swarm-dashboard.css"]" />
<SwarmStudioDashboard Scenario="MyScenario.Definition" />
```

A `SwarmStudioScenario` provides the default objective, agent profiles (display name, role, and optional avatar URL), and a delegate that runs your agents with the submitted objective and forwards their events. Agents without an avatar use `SwarmDashboardImages.DefaultBee`. On current source, you can also pass editable `Templates` and a `Provider` display description. See [Dashboard hosting and templates](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/src/ElBruno.MAF.Swarm.Dashboard/README.md#offer-playground-templates).

## Current limitations

Agents are registered before a run. Studio distributes worker turns across local processes, not the scheduler or storage. Web owns the in-memory Blackboard for each run. Runs are scoped to a browser circuit, with no durable storage, replay, pause or step-through.

The samples require Microsoft Foundry for inference. Because the models decide each step, a run may skip a review cycle, take more turns, or stop at a limit. The local Studio services are not a container or Hosted Agent deployment.

## Related Blog Posts

- [🐝 4 AI Agents, 21 Model Calls and 44,995 Tokens. Let's Open Aspire!](https://brunocapuano.wordpress.com/2026/12/23/ai-agent-swarm-aspire-genai-traces-dotnet/)
- [🐝 What Happens When AI Agents Start Talking to Each Other?](https://brunocapuano.wordpress.com/2026/12/21/ai-agent-swarm-dotnet-microsoft-agent-framework/)
- [#DotNet – Fixing "Missing required parameter: model" with Microsoft Foundry and Microsoft.Extensions.AI](https://brunocapuano.wordpress.com/2026/12/19/dotnet-fixing-missing-required-parameter-model-with-microsoft-foundry-and-microsoft-extensions-ai/)

## Developer resources

See the [contributor guide](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/CONTRIBUTING.md) to build from source and check local packages.

References: [Agent Framework agent runs](https://learn.microsoft.com/en-us/agent-framework/concepts/agents/running-agents), [workflow orchestrations](https://learn.microsoft.com/en-us/agent-framework/workflows/orchestrations/), and [Microsoft.Extensions.AI](https://learn.microsoft.com/en-us/dotnet/ai/microsoft-extensions-ai).

Licensed under the [MIT License](https://github.com/elbruno/ElBruno.MAF.Swarm/blob/main/LICENSE).
