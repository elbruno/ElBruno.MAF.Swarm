# Contributing

Use the .NET 11 SDK. From the repository root:

```powershell
dotnet restore .\ElBruno.MAF.Swarm.slnx
dotnet build .\ElBruno.MAF.Swarm.slnx -c Release --no-restore
dotnet run --project .\samples\01-HelloSwarm\HelloSwarm.csproj -c Release --no-build
```

HelloSwarm should report `Status: Completed` without model credentials. To also build and inspect the .NET 10 and .NET 11 packages and their symbols, run the same check as CI with PowerShell 7.3 or newer:

```powershell
pwsh -File .\scripts\Test-Release.ps1
```

Use an output directory with no other packages. The default is `artifacts`; pass `-PackageDirectory` to choose another directory. This command does not publish.

Keep the [runtime](docs/architecture.md) provider-neutral. Put scenario logic in samples and keep the Dashboard independent of agent names. For UI changes, check both [Swarm Studio modes](README.md#swarm-studio) with the offline simulation.
