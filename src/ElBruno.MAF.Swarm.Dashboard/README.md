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

See the [offline Swarm Studio host](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/03-SwarmStudio) for a complete example. Runs are scoped to a browser circuit and are not persisted. Aspire and a model provider are optional host choices, not Dashboard dependencies.
