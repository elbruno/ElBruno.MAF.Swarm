# Changelog

## Unreleased

- Swarm Studio: local opt-in Linux Docker hosting for Writer. Process mode is still the default; the other Studio services and both NuGet libraries are unchanged.

## [0.2.0](https://github.com/elbruno/ElBruno.MAF.Swarm/releases/tag/v0.2.0) (2026-12-28)

- Core: run and turn activities correlate execution with host traces without adding a model provider dependency.
- The packages still target .NET 10 and .NET 11. Distributed workers, the monitoring feed, and the independent observer remain Studio sample code.

- Dashboard: optional `SwarmAgentProfile.Execution` describes origin, service, deployment alias and provider. Playground and Presentation show the origin. Developer adds Inspector details and **Copy trace ID** when a host reports the run trace via `SwarmRunRequest.ReportTraceId`. Existing constructors still work.
- Studio shares the existing run trace and approved labels through optional V1 snapshot fields. Deployment export requires separate approval. The observer distinguishes live, final and stale views without changing the V2 catalog or adding remote controls.
- Multi-Swarm Studio: the sample observer can select configured applications and active or recent runs. Each producer retains up to four in-memory projections. Independent credentials, pinned HTTPS origins and per-viewer selection isolate streams. The versioned catalog reuses the V1 event stream. No remote execution controls, new packages or library API changes in this extension.
- The Studio sample adds an independent, read-only observer with a separate viewer password, authenticated loopback HTTPS/SSE, structural data by default and snapshot recovery. No Core changes or new packages. The Dashboard accepts `ObservedState` and optional `ObserverStatus` instead of a runnable `Scenario`. `SwarmDashboardState.Scenario` is nullable for observed projections, and `WithModelMetrics` is public. Embedded hosts can keep passing their existing scenario.
- Dashboard: large teams can scroll the roster and timeline. Developer uses a selectable list when the graph would be too small. Cards and nodes support keyboard selection. Long names remain available in the Inspector, broken avatars use the bundled bee, and mixed-case IDs, unknown agents and unknown task owners are shown consistently.

- Local Foundry endpoint, deployment and observability settings now use ignored root `appsettings.Local.json`, with environment-variable overrides. `setup.cs --migrate` imports recognized non-secret settings from the previous User Secrets store. Authentication defaults to `AzureCliCredential`.
- `dotnet .\setup.cs` now includes the hidden optional Studio API key prompt between deployment and sensitive telemetry. Set, keep, replace or remove the AppHost secret `Parameters:foundryApiKey` and see the effective mode after environment overrides. `--studio-key` and `--remove-studio-key` remain optional shortcuts. A nonblank key selects resource-level Responses without fallback on failure; otherwise Studio uses project Responses with `AzureCliCredential`. Console samples remain CLI-only.
- Swarm Studio now launches Researcher, Writer and Reviewer as separate .NET 11 services through Aspire. Web keeps the Coordinator and authoritative Blackboard, sends worker turns over Responses and serves turn-scoped Blackboard tools over MCP. This is sample code only, with no Core or Dashboard API changes.
- Swarm Studio and the samples run real model-backed agents only. The offline simulation, scripted chat client, provider selector and speed selector were removed.
- HelloSwarm is now a minimal real example: a coordinator and two workers on Microsoft Foundry with `AzureCliCredential`.
- Dashboard: editable `SwarmObjectiveTemplate` objectives, a `Custom` blank prompt, `SwarmProviderInfo` for the toolbar provider indicator and configuration-required state, prompt-caching metrics, and Light, Dark and System themes.
- Dashboard: `SwarmStudioScenario.IsSimulation`, `ObjectiveNote`, `Options` and `SwarmRunOptions` are obsolete and ignored. They still compile, and `SwarmStudioSession.Start(option)` still forwards the option to your delegate.
- Dashboard behavior change: the Playground tab is always available and offers the scenario objective when no templates are supplied. Hosts that only pass `Scenario` still open in Presentation, as in 0.1.0.
- CI checks credential-free startup of HelloSwarm and Swarm Studio instead of running an offline sample.

## [0.1.0](https://github.com/elbruno/ElBruno.MAF.Swarm/releases/tag/v0.1.0) (2026-12-21)

- First public package set: `ElBruno.MAF.Swarm` and `ElBruno.MAF.Swarm.Dashboard` for .NET 10 and .NET 11.
- In-process Microsoft Agent Framework collaboration with a shared Blackboard, direct messages, coordinator assignments, atomic task claiming, and public execution events.
- Reusable Blazor dashboard with Presentation and Developer modes, bundled assets, and an offline Aspire demo.
