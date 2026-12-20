# Project status: 2026-12-19 21:56 (-05:00)

## Current status

Phase 2.0 (Swarm Studio) and its Visual Refinement pass are complete and validated. The milestone is tagged `v0.2.0-preview.1`. Package versions are `0.2.0-preview.1`; nothing has been published to NuGet.

## Completed phases

- **Phase 1 to 1.7:** core runtime (`SwarmBuilder`, Blackboard, hybrid task ownership, mentions, bounded parallel scheduling, structured `SwarmEvent` stream), HelloSwarm offline sample, Microsoft Foundry sample, `setup.cs` local configuration, per-agent usage metrics, deterministic tests.
- **Phase 2.0:** Swarm Studio, a reusable Blazor dashboard (Razor Class Library) hosted by an Aspire sample, with Presentation and Developer modes, official bee assets, and the core NuGet package icon.
- **Phase 2.0 Visual Refinement:** presentation readability and animation pass (summary below).

## Phase 2.0 summary

- Presentation mode: larger transparent avatars (responsive, about 250 px at 1920x1080), state-dependent glow and ring instead of a gray border, larger labels.
- Communication animation: sender highlight, curved SVG route, traveling envelope, Blackboard entry flash, mention pulse, route to recipients, recipient pulse. Only the latest message animates, keyed by message ID, so rapid messages never queue. Agent highlights use actual runtime states.
- Idle state: "How does this Swarm work?" with the scenario description, agent names and roles from the sample, and a Run simulation button.
- Blackboard: larger text, brighter timestamps, bordered type badges, no accidental dimming, broadcasts never dimmed.
- Compact document previews (View, Expand, Copy) for Artifacts, the final output, and long messages with a Markdown heading.
- Document dialog with Preview (Markdig, raw HTML disabled, link scheme allowlist) and Markdown source; Copy uses the original text.
- Developer mode: larger agent graph with an animated envelope, Inspector with last activity, owned tasks, last published and last addressed message previews; activity strip segments with tooltips (agent, turn, start, end, duration) that select the agent.
- Full screen button plus F (full screen) and D (mode) shortcuts, ignored while typing.

## Architecture overview

- `src/ElBruno.MAF.Swarm`: core library. Depends on Microsoft Agent Framework and Microsoft.Extensions.AI only. Independent of Aspire, ASP.NET Core, and Blazor.
- `src/ElBruno.MAF.Swarm.Dashboard`: Razor Class Library. `SwarmDashboardState` reduces `SwarmEvent` values into an immutable snapshot; `SwarmStudioSession` runs one scenario per circuit; components render it. Hosts provide a `SwarmStudioScenario`.
- `samples/03-SwarmStudio`: `SwarmStudio.AppHost` (Aspire 17), `SwarmStudio.ServiceDefaults`, `SwarmStudio.Web` (Blazor Interactive Server, scripted HelloSwarm scenario, configurable delay).

See `docs/architecture.md` for details.

## Projects and dependencies

| Project | Key dependencies |
| --- | --- |
| ElBruno.MAF.Swarm | Microsoft.Agents.AI 1.29.0, Microsoft.Extensions.AI 11.1.0 |
| ElBruno.MAF.Swarm.Dashboard | Core, Microsoft.AspNetCore.Components.Web 11.0.1, Markdig 1.8.0 (new) |
| samples/01-HelloSwarm | Core, scripted offline chat client |
| samples/02-FoundrySwarm | Core, Azure.AI.Projects, Azure.Identity, user secrets |
| samples/03-SwarmStudio | Aspire.Hosting 17.0.2, OpenTelemetry 1.22.0, Dashboard |
| tests/ElBruno.MAF.Swarm.Tests | xunit.v3 4.0.4 |

SDK: .NET 11.0.101. Central Package Management, `.slnx` solution.

## Build and test results

- `dotnet build .\ElBruno.MAF.Swarm.slnx -c Release`: 0 warnings, 0 errors.
- `dotnet test --solution .\ElBruno.MAF.Swarm.slnx -c Release --no-build`: 26 passed, 0 failed.
- HelloSwarm offline: Completed, 14 turns, 25 chat client calls, 14 messages, 2/2 tasks.
- `dotnet format --verify-no-changes`: clean.
- `dotnet pack`: core package contains `swarm-nuget-icon.png` with `<icon>`; dashboard package contains the bee images as static web assets and depends on Markdig.

## Browser validation

Validated with Playwright against the Aspire-hosted app at 1920x1080 and 1366x768: Run, Stop (Cancelled, board kept), Reset (intro returns), mode switching during a run, D and F shortcuts, Full screen button, agent selection, message selection, compact preview Expand and View, Markdown Preview and source, Copy (clipboard verified). No whole-page scrolling at either size. Screenshots are in `artifacts/screenshots-refined/` and a recording in `artifacts/recording/presentation-simulation.webm` (both git-ignored).

## Simulation consistency

Runs finish with either 14 turns / 25 model calls or 15 turns / 26 model calls at every speed; messages are always 14. The Writer's TaskClaimed and the Researcher's Progress messages are published by agents running concurrently. When both are unread at the time the Coordinator is dispatched, they are handled in one Coordinator turn; otherwise the Coordinator takes two. This is expected concurrent scheduling, not a defect, so the core was not changed.

## Known limitations

- The objective is fixed by the scenario; no pause, resume, or step.
- Runs live only in the browser circuit; no persistence or replay.
- Model calls are counted per run in Swarm Studio, not per agent; tokens show N/A for scripted clients.
- Swarm Studio runs only the scripted offline scenario.

## Launch Swarm Studio

Prerequisites: .NET 11 SDK, Aspire CLI, trusted dev certificate (`dotnet dev-certs https --trust`). From the repository root:

```powershell
aspire run
```

Open the `swarmstudio` endpoint from the Aspire dashboard and press Run.

## Recommended next steps (Phase 2.1)

1. Interactive execution controls: Pause, Resume, and Step, implemented as a bounded gate in the scheduler and surfaced as events.
2. A live model scenario in Swarm Studio using `setup.cs` configuration (Foundry or local), keeping the offline scenario as default.
3. Per-agent model call and token counts in the Inspector, reusing the Phase 1.7 usage metrics.

## Outstanding technical decisions

- Where Pause and Step live: core scheduler option or a wrapper around the event stream.
- Whether the dashboard should accept the objective as user input.
- Persistence model for history and replay (in-memory export first, provider later).
- Packaging and publishing plan for the Dashboard package alongside the core.
