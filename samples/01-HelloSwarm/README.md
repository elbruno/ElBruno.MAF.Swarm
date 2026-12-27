# HelloSwarm

The smallest live Swarm sample: a coordinator and two workers use one Microsoft Foundry deployment.

Run from the repository root:

```powershell
az login
dotnet run --file .\setup.cs
dotnet run --project .\samples\01-HelloSwarm\HelloSwarm.csproj
```

`setup.cs` writes the non-secret `Foundry:Endpoint` and `Foundry:Deployment` settings to the ignored root `appsettings.Local.json`. Environment variables such as `Foundry__Endpoint` override that file. Authentication uses `AzureCliCredential`, Microsoft Entra ID and Azure RBAC. If configuration is missing or invalid, HelloSwarm exits before creating a model client or running inference.
