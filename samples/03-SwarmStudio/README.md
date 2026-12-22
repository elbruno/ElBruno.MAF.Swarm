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

## Run with Microsoft Foundry

Use an existing project deployment that supports the Responses API and function calling. Studio shares configuration with the Foundry console sample:

1. Authenticate with `az login` using an account with project inference permissions.
2. From the repository root, run `dotnet run --file .\setup.cs`. Keep the existing values if already configured.
3. Launch Studio through Aspire, or directly with `dotnet run --project .\samples\03-SwarmStudio\SwarmStudio.Web\SwarmStudio.Web.csproj --launch-profile https`.
4. Select **Microsoft Foundry**, edit or restore a template prompt (or choose **Custom**), then press **Run**. Selecting the provider does not make calls. A live run uses Azure resources and may incur charges.

The researcher uses the model's existing knowledge, not web search. The provider and credentials stay on the server. Studio uses fresh agents per run and the console sample's limits: two concurrent agents, 30 turns, five minutes and eight tool iterations per turn.

Telemetry distinguishes Swarm turns, Blackboard tool invocations and logical model calls. Logical calls include tool follow-ups, not HTTP retries. Counts sum per-agent provider-reported input, output and total tokens independently. Missing values are N/A; partial totals sum only the values received, including calls from turns that may not have finished. The Inspector shows cumulative model-call time per agent, which can overlap and is not wall time.
