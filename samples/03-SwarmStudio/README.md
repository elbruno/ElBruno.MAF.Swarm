# Swarm Studio

This Blazor sample runs four real Microsoft Agent Framework agents (Coordinator, Researcher, Writer and Reviewer) on your Microsoft Foundry deployment and shows their collaboration as it happens. It has no simulation mode.

```powershell
aspire run --apphost '.\samples\03-SwarmStudio\SwarmStudio.AppHost\SwarmStudio.AppHost.csproj'
```

Run the command from the repository root. Aspire starts **writer** and **swarmstudio**. When both are healthy, open **swarmstudio**. See the [root prerequisites](https://github.com/elbruno/ElBruno.MAF.Swarm#run-swarm-studio).

| Tab | Use it to |
| --- | --- |
| Playground | Choose or write an objective, run it, and read, copy or expand the accepted result. |
| Presentation | Follow the bees around the live Blackboard. |
| Developer | Inspect messages, task ownership, agent state and the execution timeline. |

Technical article, Comparison and Talk abstract are editable starting objectives; they contain no predefined answers. **Restore template** brings back the original text, and **Custom** starts with a blank prompt. The submitted objective stays fixed for the run. The agents decide through the Blackboard who researches, writes and reviews, so the number of turns, direct messages and review cycles varies between runs.

The toolbar shows **Microsoft Foundry** and your deployment name. If Foundry is not configured, Studio still opens: you can explore the tabs and prepare objectives, but **Run** is disabled and a compact panel shows the commands to run (`dotnet run --file .\setup.cs` and `az login`) before restarting Studio. Studio never runs anything at startup or falls back to scripted responses.

Tabs and themes never restart a run or call a model. Stop retains the conversation; Reset clears it and its telemetry but keeps your prompt.

Use the sun, moon and monitor buttons in the toolbar to pick **Light**, **Dark** or **System**. The sample opens in Light for first-time visitors; System follows the operating system, including live changes. Your choice is stored in the browser (`localStorage`) and applies on reload. Switching themes never restarts a run or changes its telemetry, and works during a run and in full screen.

## Run with Microsoft Foundry

Use an existing project deployment that supports the Responses API and function calling. Studio shares configuration with the Foundry console sample:

1. Authenticate with `az login` using an account with project inference permissions.
2. From the repository root, run `dotnet run --file .\setup.cs`. Keep the existing values if already configured.
3. Launch Studio through Aspire using the command above. The AppHost reads the repository-root `appsettings.Local.json` and passes the same Foundry and observability settings to both services. Both use `AzureCliCredential`; no second setup is needed.
4. Edit or restore a template prompt, or choose **Custom**, then press **Run**. A run uses Azure resources and may incur charges.

Authentication and provider failures appear as the run's error, for example "Azure CLI authentication failed. Run az login for the Foundry project tenant." They are distinct from the configuration-required panel, which appears before any run.

Run `dotnet run --file .\setup.cs -- --verify` from the repository root to validate the effective settings, Azure CLI authentication context and Foundry deployment metadata without inference. This does not establish model-invocation authorization. Environment variables override the local JSON file; restart the AppHost after changing either source.

The researcher uses the model's existing knowledge, not web search. The provider and credentials stay on the server. Studio uses fresh agents per run and the console sample's limits: two concurrent agents, 30 turns, five minutes and eight tool iterations per turn.

Telemetry distinguishes Swarm turns, Blackboard tool invocations and logical model calls. Logical calls include tool follow-ups, not HTTP retries. Counts sum per-agent provider-reported input, output and total tokens independently. Missing values are N/A; partial totals sum only the values received, including calls from turns that may not have finished. The Inspector shows cumulative model-call time per agent, which can overlap and is not wall time.

## One Blackboard, two processes

Writer runs separately so you can follow a real agent across a service boundary without moving the scheduler, duplicating the Blackboard or changing the Dashboard. This is a **source sample**, not part of the published NuGet 0.1.0 packages.

```mermaid
flowchart LR
    Aspire[SwarmStudio.AppHost] -. discovery .-> Web
    Aspire -. discovery .-> Writer
    subgraph Web[swarmstudio: Blazor and Swarm runtime]
        Team[Coordinator, Researcher, Reviewer] --> Board[In-memory Blackboard]
        Adapter[Remote Writer adapter]
        MCP[MCP server] --> Board
    end
    subgraph Writer[writer: ASP.NET Core .NET 11]
        Agent[MAF Writer] --> Client[MCP client]
    end
    Adapter -->|POST /responses| Agent
    Client -->|POST /mcp| MCP
    Agent --> Foundry[Microsoft Foundry]
    Team --> Foundry
```

Web sends real turn input via the OpenAI Responses protocol. Writer hosts the agent with the preview MAF Responses hosting package, runs its own model and returns the result. The model deployment is selected explicitly in both processes. Web never falls back to local Writer inference.

Web issues a random bearer capability for one Writer turn. Writer must discover the tools from Web before inference. Every stateless MCP request checks that capability. It selects the runtime's original functions for that run and agent: read, publish, create, claim and complete. Only the Coordinator can finish. Cancellation, expiry or the end of the turn invalidates access. The capability stays in HTTPS headers, not prompts or URLs.

This is a trusted local development setup. The discovery clients accept loopback HTTPS only, without redirects or application retries. The board is not durable. Do not expose the apps publicly. Production identity, ingress, containers and Foundry Hosted Agents are outside this sample.

Writer reports metrics at the end of each turn, not while inference is in flight. Responses usage carries token totals. The sample adds `X-Swarm-Model-Calls` and `X-Swarm-Model-Ticks` (cumulative model time for that turn in .NET ticks). When the hosting adapter would turn missing values into zero, `X-Swarm-Partial-Usage` preserves nullable counts and completeness flags instead. If the connection is interrupted, unreturned usage cannot be included. A Responses request can contain several model calls.

### Prompt caching metrics

When the provider reports it, Studio shows **cached input**: input tokens the provider served from its prompt cache. The telemetry bar shows total tokens and the cached input percentage; **Token details** opens the full breakdown with each agent's share, and the Developer Inspector shows the same breakdown per agent.

- Cached tokens are part of input tokens. Uncached input is input minus cached, and cached tokens are never added to the total.
- The percentage is cached input divided by input, computed from summed token counts, never by averaging percentages.
- If the provider does not report cached tokens, Studio shows N/A rather than zero. If only some calls report them, the value is marked partial and no percentage is shown.

Cached input describes reuse of a repeated prompt prefix, such as agent instructions and tool definitions. It is not the share of requests served from cache and not a cost saving. Pricing, eligibility and cache lifetime depend on the provider and model, so check your provider's billing for actual charges.

## Inspect Gen AI traces in Aspire

In the trace waterfall, follow a Writer turn across the Web HTTP call to **writer** (`POST /responses`), then look for `invoke_agent writer`, individual `chat` calls and `execute_tool`. Follow the callbacks to **swarmstudio** (`POST /mcp` and `tools/call`). MCP discovery runs before Writer invokes the model. Transport spans are not additional model or tool calls.

1. Launch the AppHost with the command above. Open the Aspire Dashboard and confirm that `swarmstudio` is healthy under **Resources**.
2. In Studio, run an objective from **Playground**, for example with the **Custom** template.
3. In Aspire, open **Traces**, set **Type** to **Gen AI**, and open the trace containing **Swarm run**. Expand **Swarm turn** and its `invoke_agent` span. The `chat` and `execute_tool` spans show each model request and each executed function, respectively. Follow-up model calls have their own spans.
4. Select an individual `chat` span to inspect the requested deployment, provider-reported response model, token usage (including `gen_ai.usage.cache_read.input_tokens` when reported) and finish reason when returned. The response model is what the provider reports; it is not proof of a particular underlying revision. Metadata also includes agent and tool names, timings and error types. Parallel turns are siblings, so their durations can overlap.

The Studio Inspector counts logical requests and sums provider-reported usage separately from OpenTelemetry. Compare it with the leaf `chat` spans, not the parent `invoke_agent` spans, which can carry aggregate usage. Neither the Studio count nor the number of inference spans is a count of physical HTTP attempts.

Telemetry is metadata-only by default: it omits prompts, completions, tool arguments and results, and hides private provider addresses and provider error descriptions.

If the filter is empty, confirm that you opened the dashboard for the current AppHost, that ordinary Studio spans arrive, and that your selected time range includes a real Foundry run. Check that the toolbar shows your deployment rather than **Not configured**, and that the deployment supports the Responses API and function calling.

If Writer is unavailable, check the two resources and their health in Aspire. Launching Web alone does not supply service discovery. For HTTPS errors, check `dotnet dev-certs https --check --trust`. If settings changed, restart the whole AppHost. A direct anonymous request to Writer or MCP is expected to fail. Inspect the resource logs rather than retrying a paid run automatically.

### Capture prompts and responses (Development only)

To capture content in a local Development session, run `dotnet run --file .\setup.cs` from the repository root and answer **Y** under **Observability** (Enter keeps the current value; N disables it). This stores `Observability:EnableSensitiveData` in `appsettings.Local.json`. Restart Studio for the change to take effect. While capture is active, Studio shows an amber **Sensitive telemetry enabled** indicator in every tab. To try it once without changing the file, set the variable only for one session instead:

```powershell
$env:Observability__EnableSensitiveData = 'true'
try {
    aspire run --apphost '.\samples\03-SwarmStudio\SwarmStudio.AppHost\SwarmStudio.AppHost.csproj'
}
finally {
    Remove-Item Env:\Observability__EnableSensitiveData
}
```

This opt-in can expose user prompts, agent instructions, model responses and tool arguments/results to the configured exporter. Use only synthetic data and a trusted local collector, and never enter credentials or private data. Do not retain or share raw traces. The setting is ignored outside Development, and the indicator reflects that effective state. Run `setup.cs` again and answer **N** to turn it off.
