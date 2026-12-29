# CollaborativeAgents

This .NET console sample registers exactly three Microsoft Agent Framework agents with the released `ElBruno.MAF.Swarm` 0.2.0 package:

- **Coordinator** assigns the Researcher and Writer tasks and alone accepts the final output.
- **Researcher** publishes a Finding addressed to Writer, then completes its own task.
- **Writer** uses that Finding, publishes an Artifact to Coordinator, and completes its own task.

The sample prints public Swarm events and task ownership without logging prompts, messages, credentials, or hidden reasoning. It checks the completed run, required messages, task owners, and Coordinator acceptance. Model responses may vary.

## Prerequisites

- .NET 10 or .NET 11 SDK
- [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli), signed in with `az login`
- An existing Microsoft Foundry project and a deployment that supports the Responses API and function calling
- The released [ElBruno.MAF.Swarm 0.2.0 NuGet package](https://www.nuget.org/packages/ElBruno.MAF.Swarm/0.2.0)

The sample authenticates with `AzureCliCredential`. It does not read or require an API key. A live run uses your Azure resources and may incur charges.

## Configure, build, and run

From the repository root, configure the non-secret project endpoint and deployment in the ignored `appsettings.Local.json`:

```powershell
az login
dotnet .\setup.cs
dotnet build .\samples\04-CollaborativeAgents\CollaborativeAgents.csproj -c Release
dotnet run --project .\samples\04-CollaborativeAgents\CollaborativeAgents.csproj -c Release --framework net10.0
```

The setup wizard also supports environment-variable overrides: `Foundry__Endpoint` and `Foundry__Deployment`. The endpoint must be the HTTPS Microsoft Foundry project endpoint. Missing or invalid settings stop the sample before it creates a model client or starts a Swarm. Do not commit local settings or credentials.

The run is bounded to two concurrent agents, 12 Swarm turns, three minutes, and four tool iterations per model request. The console reports agent states, message types, task owners, tool outcomes, elapsed time, and provider-reported token counts when available. It prints the final answer only after the Coordinator accepts it and all sample checks pass.

## Related examples and documentation

- The [Swarm Studio sample](https://github.com/elbruno/ElBruno.MAF.Swarm/tree/main/samples/03-SwarmStudio) shows a Blazor Dashboard host and a separate four-agent scenario.
- [Microsoft Agent Framework documentation](https://learn.microsoft.com/agent-framework/)
- [ElBruno.MAF.Swarm documentation](https://elbruno.github.io/ElBruno.MAF.Swarm/)
- [Core package on NuGet](https://www.nuget.org/packages/ElBruno.MAF.Swarm/0.2.0)
