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

Supply a `SwarmStudioScenario` with an objective, agent profiles, and a run delegate that passes `request.OnEvent` and `request.CancellationToken` to `Swarm.RunAsync`. Set an optional avatar URL per profile, or use `SwarmDashboardImages` for the bundled bee avatars. The component imports its own JavaScript. No assets need to be copied into the host.

See the [Swarm Studio host](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/03-SwarmStudio) for a complete example. Runs are scoped to a browser circuit and are not persisted. Aspire and a model provider are optional host choices, not Dashboard dependencies.

## Offer Playground templates

The current source adds optional `Scenarios` support; this is not in the published 0.1.0 package. Pass ordered, stable scenario instances and Playground selects the first. The same session drives Playground (objectives and results), Presentation (agents and Blackboard), and Developer (messages, tasks, inspector and timeline).

```razor
<SwarmStudioDashboard Scenarios="Templates" />

@code {
    private IReadOnlyList<SwarmStudioScenario> Templates = [];

    protected override void OnInitialized()
    {
        // MySwarm is a host-configured Swarm; these names match its registrations.
        SwarmAgentProfile[] agents =
        [
            new("coordinator", "Coordinator", "Plans and delegates."),
            new("analyst", "Analyst", "Summarizes findings.", MyAvatars.Analyst)
        ];
        Templates =
        [
            Create("Summary", "Summarize the project findings."),
            Create("Action list", "Turn the findings into three next steps.")
        ];

        SwarmStudioScenario Create(string name, string objective) =>
            new(objective, agents, request => MySwarm.RunAsync(objective, request.OnEvent, request.CancellationToken))
            {
                TemplateName = name,
                TemplateIcon = "article"
            };
    }
}
```

Set `IsSimulation = true` only for scripted providers. Scripted template objectives are read-only. The existing `Scenario` parameter still opens Presentation (or Developer with `StartInDeveloperMode`).

## Opt in to live prompts (source only)

Pass one optional `LiveProvider` when you supply Playground templates. Nothing runs when the user selects it. Your delegate builds a fresh Swarm with the same agent names as the templates and uses the immutable `request.Objective`:

```razor
<SwarmStudioDashboard Scenarios="Templates" LiveProvider="Live" />

@code {
    private SwarmStudioLiveProvider Live => new("My provider", request =>
        BuildMySwarm().RunAsync(request.Objective, request.OnEvent, request.CancellationToken));
}
```

In the example, `BuildMySwarm` is host code. Sanitize events, errors and diagnostics before handing them to the Dashboard. A provider with a null delegate and an `UnavailableReason` explains missing configuration without affecting Simulation. The host can optionally call `request.ReportModelMetrics` with an agent name and cumulative `SwarmModelMetrics` snapshot; each snapshot replaces the previous one for that agent. Use null for missing token counts rather than estimating them. The Dashboard neither constructs providers nor acquires credentials.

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
<SwarmStudioDashboard Scenarios="Templates" DefaultTheme="SwarmDashboardTheme.Light" SensitiveTelemetry="CaptureEnabled" />
```

To avoid a brief flash of the default theme on reload, a host can apply the stored choice in its page `<head>`:

```html
<script>try { const t = localStorage.getItem("elbruno.maf.swarm.dashboard.theme"); if (["light", "dark", "system"].includes(t)) document.documentElement.dataset.sdTheme = t; } catch { }</script>
```

Set `SensitiveTelemetry` to true only when the host's telemetry is actually configured to export prompts, responses or tool content. The Dashboard then shows a warning indicator; it never changes telemetry itself.
