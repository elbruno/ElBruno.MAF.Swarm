# HelloSwarm

The smallest live Swarm sample: a coordinator and two workers use one Microsoft Foundry deployment.

Run from the repository root:

```powershell
az login
dotnet .\setup.cs
dotnet run --project .\samples\01-HelloSwarm\HelloSwarm.csproj
```

Press Enter at the optional API key prompt. The key applies only to Swarm Studio. HelloSwarm uses `AzureCliCredential`, Microsoft Entra ID and Azure RBAC.

`setup.cs` writes the non-secret `Foundry:Endpoint` and `Foundry:Deployment` settings to the ignored root `appsettings.Local.json`. Environment variables such as `Foundry__Endpoint` override that file. If configuration is missing or invalid, HelloSwarm exits before creating a model client or running inference.
