# Contributing

Use the .NET 11 SDK. From the repository root:

```powershell
dotnet restore .\ElBruno.MAF.Swarm.slnx
dotnet build .\ElBruno.MAF.Swarm.slnx -c Release --no-restore
```

The samples run real agents on Microsoft Foundry, so CI never calls a model. To run the same checks as CI with PowerShell 7.3 or newer (build, credential-free startup checks for HelloSwarm and Swarm Studio, and inspection of the .NET 10 and .NET 11 packages and their symbols):

```powershell
pwsh -File .\scripts\Test-Release.ps1
```

The startup checks use an isolated temporary environment without local configuration or Azure credentials, so they never read your Foundry settings. Use an output directory with no other packages. The default is `artifacts`; pass `-PackageDirectory` to choose another directory. This command does not publish.

Keep the [runtime](docs/architecture.md) provider-neutral. Put scenario logic in samples and keep the Dashboard independent of agent names. Do not add scripted or simulated execution to the samples. For UI changes, check the three [Swarm Studio tabs](README.md#swarm-studio) with and without Foundry configuration; a live run uses your Azure resources.
