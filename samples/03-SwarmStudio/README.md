# Swarm Studio

This Blazor sample runs the real Swarm runtime. It starts in Simulation with scripted chat clients and needs no AI service, credentials, or User Secrets for that mode.

```powershell
aspire run --apphost '.\samples\03-SwarmStudio\SwarmStudio.AppHost\SwarmStudio.AppHost.csproj'
```

Run the command from the repository root, then open the `swarmstudio` resource endpoint. See the [root prerequisites](https://github.com/elbruno/ElBruno.MAF.Swarm#run-swarm-studio).

| Tab | Use it to |
| --- | --- |
| Playground | Select a scenario, read its objective and read, copy or expand the approved result. |
| Presentation | Follow the bees around the live Blackboard. |
| Developer | Inspect messages, task ownership, agent state and the execution timeline. |

Pick Technical article (C# and offline testing), Comparison (local versus cloud model hosting), or Talk abstract (a conference proposal). Each uses HelloSwarm's real tool-driven delegation, claiming, direct messaging, correction, and approval flow. Custom lets you draft a prompt offline, but does not run a script in place of answering it.

Speed changes the simulated delay per call and is set before running. Tabs never restart a run. Stop retains the conversation; Reset clears it but keeps the selected template.

Use the sun, moon and monitor buttons in the toolbar to pick **Light**, **Dark** or **System**. The sample opens in Light for first-time visitors; System follows the operating system, including live changes. Your choice is stored in the browser (`localStorage`) and applies on reload. Switching themes never restarts a run or changes its telemetry, and works during a run and in full screen.

## Run with Microsoft Foundry

Use an existing project deployment that supports the Responses API and function calling. Studio shares configuration with the Foundry console sample:

1. Authenticate with `az login` using an account with project inference permissions.
2. From the repository root, run `dotnet run --file .\setup.cs`. Keep the existing values if already configured.
3. Launch Studio through Aspire, or directly with `dotnet run --project .\samples\03-SwarmStudio\SwarmStudio.Web\SwarmStudio.Web.csproj --launch-profile https`.
4. Select **Microsoft Foundry**, edit or restore a template prompt (or choose **Custom**), then press **Run**. Selecting the provider does not make calls. A live run uses Azure resources and may incur charges.

The researcher uses the model's existing knowledge, not web search. The provider and credentials stay on the server. Studio uses fresh agents per run and the console sample's limits: two concurrent agents, 30 turns, five minutes and eight tool iterations per turn.

Telemetry distinguishes Swarm turns, Blackboard tool invocations and logical model calls. Logical calls include tool follow-ups, not HTTP retries. Counts sum per-agent provider-reported input, output and total tokens independently. Missing values are N/A; partial totals sum only the values received, including calls from turns that may not have finished. The Inspector shows cumulative model-call time per agent, which can overlap and is not wall time.

### Prompt caching metrics

When the provider reports it, Studio shows **cached input**: input tokens the provider served from its prompt cache. The telemetry bar shows total tokens and the cached input percentage; **Token details** opens the full breakdown with each agent's share, and the Developer Inspector shows the same breakdown per agent.

- Cached tokens are part of input tokens. Uncached input is input minus cached, and cached tokens are never added to the total.
- The percentage is cached input divided by input, computed from summed token counts, never by averaging percentages.
- If the provider does not report cached tokens, Studio shows N/A rather than zero. If only some calls report them, the value is marked partial and no percentage is shown.
- Simulation never shows token or cache data.

Cached input describes reuse of a repeated prompt prefix, such as agent instructions and tool definitions. It is not the share of requests served from cache and not a cost saving. Pricing, eligibility and cache lifetime depend on the provider and model, so check your provider's billing for actual charges.

## Inspect Gen AI traces in Aspire

1. Launch the AppHost with the command above. Open the Aspire Dashboard and confirm that `swarmstudio` is healthy under **Resources**.
2. In Studio, run **Microsoft Foundry** from **Playground**, for example with the **Custom** template. Simulation runs do not emit provider inference spans.
3. In Aspire, open **Traces**, set **Type** to **Gen AI**, and open the trace containing **Swarm run**. Expand **Swarm turn** and its `invoke_agent` span. The `chat` and `execute_tool` spans show each model request and each executed function, respectively. Follow-up model calls have their own spans.
4. Select an individual `chat` span to inspect the requested deployment, provider-reported response model, token usage (including `gen_ai.usage.cache_read.input_tokens` when reported) and finish reason when returned. The response model is what the provider reports; it is not proof of a particular underlying revision. Metadata also includes agent and tool names, timings and error types. Parallel turns are siblings, so their durations can overlap.

The Studio Inspector counts logical requests and sums provider-reported usage separately from OpenTelemetry. Compare it with the leaf `chat` spans, not the parent `invoke_agent` spans, which can carry aggregate usage. Neither the Studio count nor the number of inference spans is a count of physical HTTP attempts.

Telemetry is metadata-only by default: it omits prompts, completions, tool arguments and results, and hides private provider addresses and provider error descriptions.

If the filter is empty, confirm that you opened the dashboard for the current AppHost, that ordinary Studio spans arrive, and that your selected time range includes a real Foundry run. Check that the **Microsoft Foundry** provider is available in Playground and that the deployment supports the Responses API and function calling. A standalone Web launch without an OTLP endpoint does not send telemetry to Aspire.

### Capture prompts and responses (Development only)

To capture content in a local Development session, run `dotnet run --file .\setup.cs` from the repository root and answer **Y** under **Observability** (Enter keeps the current value; N disables it). This stores `Observability:EnableSensitiveData` in the shared User Secrets. Restart Studio for the change to take effect. While capture is active, Studio shows an amber **Sensitive telemetry enabled** indicator in every tab. To try it once without changing User Secrets, set the variable only for one session instead:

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
