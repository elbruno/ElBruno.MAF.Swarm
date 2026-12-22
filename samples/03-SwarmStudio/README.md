# Swarm Studio

This Aspire-hosted Blazor sample runs the real Swarm runtime using scripted chat clients. No AI service, credentials, or User Secrets are required.

```powershell
aspire run --apphost '.\samples\03-SwarmStudio\SwarmStudio.AppHost\SwarmStudio.AppHost.csproj'
```

Run the command from the repository root, then open the `swarmstudio` resource endpoint. See the [root prerequisites](https://github.com/elbruno/ElBruno.MAF.Swarm#run-swarm-studio).

| Tab | Use it to |
| --- | --- |
| Playground | Select a scenario, read its objective and read, copy or expand the approved result. |
| Presentation | Follow the bees around the live Blackboard. |
| Developer | Inspect messages, task ownership, agent state and the execution timeline. |

Pick Technical article (C# and offline testing), Comparison (local versus cloud model hosting), or Talk abstract (a conference proposal). Each uses HelloSwarm's real tool-driven delegation, claiming, direct messaging, correction, and approval flow with different content. Custom prompts and live Foundry execution are not available here.

Speed changes the simulated delay per call and is set before running. Tabs never restart a run. Stop retains the conversation; Reset clears it but keeps the selected template.
