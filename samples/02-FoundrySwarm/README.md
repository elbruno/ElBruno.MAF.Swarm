# FoundrySwarm

Four in-process Microsoft Agent Framework agents collaborate using one Microsoft Foundry deployment.

Run from the repository root:

```powershell
az login
dotnet .\setup.cs
dotnet run --project .\samples\02-FoundrySwarm\FoundrySwarm.csproj
```

Press Enter at the optional API key prompt. The key applies only to Swarm Studio. FoundrySwarm uses `AzureCliCredential`, Microsoft Entra ID and Azure RBAC.

`setup.cs` writes the non-secret `Foundry:Endpoint` and `Foundry:Deployment` settings to the ignored root `appsettings.Local.json`. Environment variables such as `Foundry__Endpoint` override that file. Missing or invalid settings stop the sample before model inference. A run uses Azure resources and may incur charges.
