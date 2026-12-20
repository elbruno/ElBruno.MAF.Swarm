# ElBruno.MAF.Swarm

Build a small, provider-neutral .NET framework for collaborative Microsoft Agent Framework agents. Aim for under ten lines to register agents and run a Swarm. Use English for code, comments, documentation, project descriptions, and commit messages.

- Keep it simple. Complete the requested task without unrelated work, unnecessary approval requests, or invented requirements. Prefer standard .NET and composition over extra packages, layers, or abstractions.
- Preserve compatibility with Microsoft Agent Framework and Microsoft.Extensions.AI. Use real `AIAgent` instances and supported tool APIs. Do not create an agent abstraction or an LLM client for the core.
- Preserve hybrid autonomy: coordinators assign work, agents can atomically claim open tasks, and participants collaborate using public Blackboard messages. Keep sessions per run, routing explicit, and execution bounded.
- Keep the core independent of Aspire, ASP.NET Core, Blazor, and persistence providers. Expose structured public execution events for dashboards; never expose hidden model reasoning.
- Reusable dashboard UI lives in the `ElBruno.MAF.Swarm.Dashboard` Razor Class Library and consumes only `SwarmEvent` values. Keep it independent of specific agent names; hosts supply scenarios and avatar mappings. Do not duplicate its static assets into hosts.
- Keep the core domain-neutral. Put scripted workflows in samples or tests, not in the scheduler. Prefer a few deterministic tests that exercise real routing and ownership.
- The solution contains the core library, the dashboard library, the HelloSwarm, FoundrySwarm, and Swarm Studio samples, and one test project. Do not add projects without need. Build in Release and run the tests and offline sample after changes to execution; validate Swarm Studio with `aspire run` after dashboard changes.
- All local development configuration for samples and future projects, including Aspire applications, is managed through the repository root `setup.cs` file (`dotnet run --file .\setup.cs`). When a new project introduces a required local setting, add it to `setup.cs`, reuse existing values, and never ask the developer to enter the same value twice.
