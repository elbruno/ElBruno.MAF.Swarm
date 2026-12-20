# ElBruno.MAF.Swarm

Build a small, provider-neutral .NET framework for collaborative Microsoft Agent Framework agents. Aim for under ten lines to register agents and run a Swarm. Use English for code, comments, documentation, project descriptions, and commit messages.

- Keep it simple. Complete the requested task without unrelated work, unnecessary approval requests, or invented requirements. Prefer standard .NET and composition over extra packages, layers, or abstractions.
- Preserve compatibility with Microsoft Agent Framework and Microsoft.Extensions.AI. Use real `AIAgent` instances and supported tool APIs. Do not create an agent abstraction or an LLM client for the core.
- Preserve hybrid autonomy: coordinators assign work, agents can atomically claim open tasks, and participants collaborate using public Blackboard messages. Keep sessions per run, routing explicit, and execution bounded.
- Keep the core independent of Aspire, ASP.NET Core, Blazor, and persistence providers. Expose structured public execution events for a future reusable dashboard; never expose hidden model reasoning.
- Keep the core domain-neutral. Put scripted workflows in samples or tests, not in the scheduler. Prefer a few deterministic tests that exercise real routing and ownership.
- Keep the initial solution to one library, HelloSwarm, and a test project. Build in Release and run the tests and offline sample after changes to execution.
- All local development configuration for samples and future projects, including Aspire applications, is managed through the repository root `setup.cs` file (`dotnet run --file .\setup.cs`). When a new project introduces a required local setting, add it to `setup.cs`, reuse existing values, and never ask the developer to enter the same value twice.
