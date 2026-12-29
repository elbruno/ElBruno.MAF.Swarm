# CollaborativeAgents

This .NET console sample registers exactly three Microsoft Agent Framework agents with the released `ElBruno.MAF.Swarm` 0.2.0 package:

- **Coordinator** assigns the Researcher and Writer tasks and alone accepts the final output.
- **Researcher** publishes a Finding addressed to Writer, then completes its own task.
- **Writer** uses that Finding, publishes an Artifact to Coordinator, and completes its own task.

The sample prints public Swarm events and task ownership, with a bounded preview of the Researcher Finding and Writer Artifact. It does not log the objective, credentials, or hidden reasoning. It checks that the Writer reused a phrase from the Finding, task owners completed their own work, and the Coordinator accepted the result. Model responses may vary.

## Prerequisites

- .NET 11 SDK (primary target; the sample also retains its .NET 10 target)
- [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli), signed in with `az login`
- An existing Microsoft Foundry project and a deployment that supports the Responses API and function calling
- The released [ElBruno.MAF.Swarm 0.2.0 NuGet package](https://www.nuget.org/packages/ElBruno.MAF.Swarm/0.2.0)

The sample authenticates with `AzureCliCredential`. It does not read or require an API key. A live run uses your Azure resources and may incur charges.

## Configure, build, and run

From the repository root, configure the console User Secrets and AppHost parameters:

```powershell
dotnet --version
az login
dotnet .\setup.cs
dotnet build .\samples\04-CollaborativeAgents\CollaborativeAgents.csproj -c Release --framework net11.0
dotnet run --project .\samples\04-CollaborativeAgents\CollaborativeAgents.csproj -c Release --framework net11.0
```

The sample's primary target is `net11.0`; its `net10.0` target remains available for compatibility builds. Verify that `dotnet --version` selects the .NET 11 SDK. The console sample explicitly loads `Foundry:Endpoint` and `Foundry:Deployment` from .NET User Secrets and then loads environment variables, which take precedence. `setup.cs` configures this shared console store and the AppHost's native parameters in one step. The endpoint must be the HTTPS Microsoft Foundry project endpoint. Missing or invalid settings stop the sample before it creates a model client or starts a Swarm. User Secrets are for local development, not production secret storage.

The run is bounded to two concurrent agents, 12 Swarm turns, three minutes, and four tool iterations per model request. The console reports agent states, message types, task owners, tool outcomes, elapsed time, and provider-reported token counts when available. It prints the final answer only after the Coordinator accepts it and all sample checks pass.

## Related examples and documentation

- The [Swarm Studio sample](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/03-SwarmStudio) shows a Blazor Dashboard host and a separate four-agent scenario.
- [Microsoft Agent Framework documentation](https://learn.microsoft.com/agent-framework/)
- [ElBruno.MAF.Swarm documentation](https://elbruno.github.io/ElBruno.MAF.Swarm/)
- [Core package on NuGet](https://www.nuget.org/packages/ElBruno.MAF.Swarm/0.2.0)
