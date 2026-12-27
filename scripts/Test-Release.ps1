param(
    [string]$Version,
    [string]$PackageDirectory = 'artifacts'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $repoRoot = (Get-Location).Path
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
    # Keep sample smoke checks independent of local files and environment overrides; neither sample may infer.
    $noLocalConfiguration = [IO.Directory]::CreateTempSubdirectory('swarm-no-local-configuration-')
    $settingNames = 'Foundry__Endpoint', 'Foundry__Deployment', 'Observability__EnableSensitiveData'
    $savedSettings = @{}
    foreach ($name in $settingNames) { $savedSettings[$name] = [Environment]::GetEnvironmentVariable($name) }
    $saved = $env:APPDATA, $env:ASPNETCORE_ENVIRONMENT
    $env:APPDATA = $noLocalConfiguration.FullName
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    foreach ($name in $settingNames) { Remove-Item "Env:\$name" -ErrorAction SilentlyContinue }
    try {
        $PSNativeCommandUseErrorActionPreference = $false
        Push-Location $noLocalConfiguration.FullName
        try {
            $helloProject = Join-Path $repoRoot 'samples\01-HelloSwarm\HelloSwarm.csproj'
            $hello = dotnet run --project $helloProject -c Release --no-build 2>&1
            $helloExitCode = $LASTEXITCODE
        }
        finally {
            Pop-Location
        }
        if ($helloExitCode -ne 2 -or "$hello" -notmatch 'configuration required') {
            throw "HelloSwarm must stop before inference without configuration: $hello"
        }
        $PSNativeCommandUseErrorActionPreference = $true

        $web = 'samples/03-SwarmStudio/SwarmStudio.Web'
        $log = Join-Path $noLocalConfiguration.FullName 'studio.log'
        $studio = Start-Process dotnet -ArgumentList "bin/Release/net11.0/SwarmStudio.Web.dll", '--urls', 'http://127.0.0.1:0' `
            -WorkingDirectory $web -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru
        try {
            $deadline = [DateTime]::UtcNow.AddSeconds(60)
            do {
                if ($studio.HasExited) { throw "Swarm Studio exited: $(Get-Content "$log.err" -Raw)" }
                $listening = Select-String -LiteralPath $log -Pattern 'Now listening on: (http://127\.0\.0\.1:\d+)'
                Start-Sleep -Milliseconds 250
            } until ($listening -or [DateTime]::UtcNow -ge $deadline)
            if (-not $listening) { throw "Swarm Studio did not start: $(Get-Content $log -Raw)" }

            $url = [uri]$listening.Matches[0].Groups[1].Value
            $page = (Invoke-WebRequest $url).Content
            if ($page -notmatch 'Microsoft Foundry configuration required' -or $page -notmatch 'setup\.cs' -or $page -notmatch 'Talk abstract') {
                throw 'Swarm Studio did not render the configuration-required Playground.'
            }
            $assets = @([regex]::Matches($page, '(?:href|src)="(_content/ElBruno\.MAF\.Swarm\.Dashboard/[^"]+)"').ForEach({ $_.Groups[1].Value })) +
                '_content/ElBruno.MAF.Swarm.Dashboard/swarm-dashboard.js'
            if (-not ($assets -match '\.css$')) { throw 'Swarm Studio did not reference the Dashboard stylesheet.' }
            foreach ($asset in $assets | Sort-Object -Unique) {
                if ((Invoke-WebRequest ([uri]::new($url, $asset))).StatusCode -ne 200) { throw "Missing Dashboard asset: $asset" }
            }
            Write-Host "Swarm Studio rendered without configuration; $(@($assets | Sort-Object -Unique).Count) Dashboard assets returned HTTP 200."
        }
        finally {
            if (-not $studio.HasExited) { Stop-Process -Id $studio.Id }
            $studio.WaitForExit()
        }
    }
    finally {
        $env:APPDATA, $env:ASPNETCORE_ENVIRONMENT = $saved
        foreach ($name in $settingNames) {
            if ($null -eq $savedSettings[$name]) {
                Remove-Item "Env:\$name" -ErrorAction SilentlyContinue
            }
            else {
                [Environment]::SetEnvironmentVariable($name, $savedSettings[$name])
            }
        }
        $noLocalConfiguration.Delete($true)
    }

    foreach ($project in $core, $dashboard) {
        dotnet pack $project -c Release --no-build $versionProperty -o $PackageDirectory
    }

    & "$PSScriptRoot/Validate-Packages.ps1" -PackageDirectory $PackageDirectory -Version $Version
    if ($env:GITHUB_OUTPUT) {
        Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "package_version=$packageVersion"
    }
}
finally {
    Pop-Location
}
