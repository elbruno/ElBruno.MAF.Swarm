# HelloSwarm

The smallest live Swarm sample: a coordinator and two workers use one Microsoft Foundry deployment.

Run from the repository root:

```powershell
az login
dotnet .\setup.cs
dotnet run --project .\samples\01-HelloSwarm\HelloSwarm.csproj
```

`setup.cs` configures the shared console User Secrets store and the Swarm Studio AppHost parameters. The wizard reports whether the endpoint and deployment are configured without displaying their values; Enter keeps them. Press Enter at the hidden API key prompt to preserve the current key. HelloSwarm uses `AzureCliCredential`, Microsoft Entra ID and Azure RBAC.

HelloSwarm explicitly loads `Foundry:Endpoint` and `Foundry:Deployment` from standard .NET User Secrets, then applies environment-variable overrides such as `Foundry__Endpoint`. Missing or invalid settings stop the sample before it creates a model client or runs inference. User Secrets are for local development, not production secret storage.
