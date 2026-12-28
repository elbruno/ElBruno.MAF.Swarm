# ElBruno.MAF.Swarm.Dashboard

A reusable Blazor Razor Class Library that visualizes public `SwarmEvent` values from [ElBruno.MAF.Swarm](https://github.com/elbruno/ElBruno.MAF.Swarm). It shows the shared Blackboard, agent activity, work ownership, and final output in Presentation and Developer modes.

## Installation

Install [ElBruno.MAF.Swarm.Dashboard 0.1.0](https://www.nuget.org/packages/ElBruno.MAF.Swarm.Dashboard/0.1.0) in a Blazor Web App with interactive server rendering:

```shell
dotnet add package ElBruno.MAF.Swarm.Dashboard --version 0.1.0
```

The Dashboard brings in the matching core package. It supports Blazor server hosting on .NET 10 and .NET 11. The .NET 10 build uses the ASP.NET Core shared framework.

## Add the Dashboard to a host

In `Program.cs`, add the Dashboard alongside the host's interactive Razor components:

```csharp
using ElBruno.MAF.Swarm.Dashboard;

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddSwarmDashboard();
```

Use `app.MapStaticAssets()` and `app.MapRazorComponents<App>().AddInteractiveServerRenderMode()`. In `App.razor`, link the packaged stylesheet:

```razor
<link rel="stylesheet" href="@Assets["_content/ElBruno.MAF.Swarm.Dashboard/swarm-dashboard.css"]" />
```

Import `ElBruno.MAF.Swarm.Dashboard` and `ElBruno.MAF.Swarm.Dashboard.Components`, then render the component on an interactive page:

```razor
<SwarmStudioDashboard Scenario="MyScenario.Definition" />
```

Supply a `SwarmStudioScenario` with a default objective, agent profiles and a run delegate. In 0.1.0 pass your scenario objective, `request.OnEvent` and `request.CancellationToken` to `Swarm.RunAsync`. Current source adds `request.Objective` for editable prompts. Set an optional avatar URL per profile, or use `SwarmDashboardImages` for the bundled bee avatars. The component imports its own JavaScript. No assets need to be copied into the host.

See the [Swarm Studio host](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/03-SwarmStudio) for a complete example. Runs are scoped to a browser circuit and are not persisted. Aspire and a model provider are optional host choices, not Dashboard dependencies.

## Working with larger teams (current source)

The roster comes from the scenario and runtime events. Playground and Presentation wrap or scroll the team so you can still reach the Blackboard and controls. Developer switches from the two-column graph to a scrollable list when the drawing would be too tall or the panel too small. The list marks who published the latest message and who it addressed. The timeline scrolls separately.

Select a card, graph node or list entry with a click or with Tab and Enter or Space. Switch to Developer to inspect a selection, including the full name if a label is shortened. Agent IDs match without regard to case. An unknown owner is shown separately from an unclaimed task. Missing or broken avatars use the bundled bee.

These changes are not in 0.1.0. The layout has been exercised with teams of 1, 3, 4, 5, 10 and 20. This is not a capacity guarantee.

## Describe execution and observe a run (current source)

Existing profiles need no changes. To show where an agent runs, provide approved display labels:

```csharp
var analyst = new SwarmAgentProfile("analyst", "Analyst", "Summarizes findings.")
{
    Execution = new(SwarmExecutionOrigin.RemoteService, "analysis", "summary-small", "Team model")
};
```

`InProcess`, `RemoteService` and `ExternalAgent` are relative to the runtime. Omit `Execution` or use `Unknown` when locality is not known. Model location is independent. A deployment alias is not a model revision. The Inspector shows details; cards show only known origins.

If your host has the actual run activity, pass its `ActivityTraceId` to `request.ReportTraceId?.Invoke(...)`. The Inspector can copy the first nonzero ID for that run. No dashboard URL, credentials or tracing SDK are needed.

For read-only rendering, pass `ObservedState` and optionally `ObserverStatus` instead of `Scenario`. The same components display host-supplied state without a run delegate or execution controls. Guard nullable `Scenario` on the component and `SwarmDashboardState` when reading observed data. The [sample observer](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/03-SwarmStudio#independent-observer) handles authorization, selection and transport outside the library.

## Offer Playground templates

The current source adds the following optional parameters; they are not in the published 0.1.0 package. Every objective is editable: `Templates` are starting points, **Custom** starts blank, and **Restore template** brings back the original text. The scenario's single `RunAsync` delegate runs whichever objective the user submits. `Provider` is display metadata for the toolbar; while it has `SetupSteps`, Run is disabled and the steps are shown with copy buttons. The same session drives Playground (objectives and results), Presentation (agents and Blackboard), and Developer (messages, tasks, inspector and timeline).

```razor
<SwarmStudioDashboard Scenario="Scenario" Templates="Templates" Provider="Provider" />

@code {
    // BuildMySwarm is host code that registers your agents; these names match its registrations.
    private static readonly SwarmStudioScenario Scenario = new("Summarize the project findings.",
        [new("coordinator", "Coordinator", "Plans and delegates."), new("analyst", "Analyst", "Summarizes findings.", MyAvatars.Analyst)],
        request => BuildMySwarm().RunAsync(request.Objective, request.OnEvent, request.CancellationToken));

    private static readonly SwarmObjectiveTemplate[] Templates =
        [new("Summary", "Summarize the project findings."), new("Action list", "Turn the findings into three next steps.")];

    private static readonly SwarmProviderInfo Provider = new("My provider", "my-model");
}
```

Without `Templates`, Playground offers the scenario's objective. When a host only passes `Scenario`, the Dashboard opens in Presentation (or Developer with `StartInDeveloperMode`), as in 0.1.0. The obsolete `IsSimulation`, `ObjectiveNote`, `Options` and `SwarmRunOptions` members from 0.1.0 still compile but are ignored; `SwarmStudioSession.Start(option)` still forwards its option to your delegate.

## Report execution metrics (source only)

Sanitize events, errors and diagnostics before handing them to the Dashboard. The Dashboard neither constructs providers nor acquires credentials. The host can optionally call `request.ReportModelMetrics` with an agent name and cumulative `SwarmModelMetrics` snapshot; each snapshot replaces the previous one for that agent. Use null for missing token counts rather than estimating them.

Set the optional `CachedInputTokens` (a subset of input tokens) when the provider reports prompt-cache reads, and `CachedInputIncomplete` when some calls reported input without a cached count. The Dashboard then shows cached and uncached input and the cached share, computed from token counts:

```csharp
request.ReportModelMetrics?.Invoke("writer", new(calls, input, output, total, modelTime, usageIncomplete)
{
    CachedInputTokens = cachedInput,
    CachedInputIncomplete = cachedIncomplete
});
```

## Themes and sensitive telemetry indicator (source only)

The Dashboard supports Light, Dark and System themes with a toolbar selector. `DefaultTheme` sets the theme used until the user picks one; it defaults to `Dark`, so existing hosts look the same. The user's choice is stored in browser `localStorage` under `elbruno.maf.swarm.dashboard.theme`. System follows the operating system preference through CSS.

```razor
<SwarmStudioDashboard Scenario="Scenario" DefaultTheme="SwarmDashboardTheme.Light" SensitiveTelemetry="CaptureEnabled" />
```

To avoid a brief flash of the default theme on reload, a host can apply the stored choice in its page `<head>`:

```html
<script>try { const t = localStorage.getItem("elbruno.maf.swarm.dashboard.theme"); if (["light", "dark", "system"].includes(t)) document.documentElement.dataset.sdTheme = t; } catch { }</script>
```

Set `SensitiveTelemetry` to true only when the host's telemetry is actually configured to export prompts, responses or tool content. The Dashboard then shows a warning indicator; it never changes telemetry itself.
