param(
    [string]$Version,
    [string]$PackageDirectory = 'artifacts'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $solution = 'ElBruno.MAF.Swarm.slnx'
    $core = 'src/ElBruno.MAF.Swarm/ElBruno.MAF.Swarm.csproj'
    $dashboard = 'src/ElBruno.MAF.Swarm.Dashboard/ElBruno.MAF.Swarm.Dashboard.csproj'
    if (-not $Version) {
        $Version = (dotnet msbuild $core -nologo -getProperty:Version).Trim()
    }

    $number = '(?:0|[1-9][0-9]*)'
    $pre = "(?:$number|[0-9]*[A-Za-z-][0-9A-Za-z-]*)"
    $semver = "\A$number\.$number\.$number(?:-$pre(?:\.$pre)*)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z"
    if ($Version -cnotmatch $semver) { throw 'Expected a semantic version such as 0.1.0 or 0.1.0-preview.1.' }
    # NuGet preserves build metadata in the nuspec but omits it from package filenames and identities.
    $packageVersion = ($Version -split '\+', 2)[0]
    $assemblyVersion = [version](($packageVersion -split '-', 2)[0] + '.0')
    if (($assemblyVersion.Major, $assemblyVersion.Minor, $assemblyVersion.Build | Measure-Object -Maximum).Maximum -gt 65534) {
        throw 'Version components exceed the assembly version limit.'
    }

    $versionProperty = "-p:Version=$Version"
    dotnet restore $solution $versionProperty
    dotnet build $solution -c Release --no-restore $versionProperty
    dotnet test --solution $solution -c Release --no-build $versionProperty
    dotnet run --project samples/01-HelloSwarm/HelloSwarm.csproj -c Release --no-build
    foreach ($project in $core, $dashboard) {
        dotnet pack $project -c Release --no-build $versionProperty -o $PackageDirectory
    }

    & "$PSScriptRoot/Validate-Packages.ps1" -PackageDirectory $PackageDirectory -Version $Version
    & "$PSScriptRoot/Test-PackageConsumers.ps1" -PackageDirectory $PackageDirectory -Version $packageVersion
    if ($env:GITHUB_OUTPUT) {
        Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "package_version=$packageVersion"
    }
}
finally {
    Pop-Location
}
