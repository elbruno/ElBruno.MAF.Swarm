# FoundrySwarm

Four in-process Microsoft Agent Framework agents collaborate using one Microsoft Foundry deployment.

Run from the repository root:

```powershell
az login
dotnet run --file .\setup.cs
dotnet run --project .\samples\02-FoundrySwarm\FoundrySwarm.csproj
```

`setup.cs` writes the non-secret `Foundry:Endpoint` and `Foundry:Deployment` settings to the ignored root `appsettings.Local.json`. Environment variables such as `Foundry__Endpoint` override that file. Authentication uses `AzureCliCredential`, Microsoft Entra ID and Azure RBAC. Missing or invalid settings stop the sample before model inference. A run uses Azure resources and may incur charges.
