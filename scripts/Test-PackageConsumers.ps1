param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [Parameter(Mandatory)][string]$Version
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repo = Split-Path $PSScriptRoot -Parent
$PackageDirectory = (Resolve-Path -LiteralPath $PackageDirectory).Path
$core = 'ElBruno.MAF.Swarm'
$dashboard = "$core.Dashboard"
$scratch = [IO.Directory]::CreateTempSubdirectory('swarm-consumers-')
Push-Location $scratch.FullName
try {
    $feed = New-Item -ItemType Directory feed
    foreach ($id in $core, $dashboard) {
        $source = Join-Path $PackageDirectory "$id.$Version.nupkg"
        Copy-Item -LiteralPath $source -Destination $feed
    }

    @"
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local">
      <package pattern="$core" />
      <package pattern="$dashboard" />
    </packageSource>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content NuGet.Config

    $cache = Join-Path $scratch.FullName 'packages'
    $config = Join-Path $scratch.FullName 'NuGet.Config'
    foreach ($target in 'net10.0', 'net11.0') {
        $console = New-Item -ItemType Directory "console-$target"
        $web = New-Item -ItemType Directory "web-$target"
        foreach ($project in @(
            @{ Directory = $console; Sdk = 'Microsoft.NET.Sdk'; Id = $core },
            @{ Directory = $web; Sdk = 'Microsoft.NET.Sdk.Web'; Id = $dashboard }
        )) {
            @"
<Project Sdk="$($project.Sdk)">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$target</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="$($project.Id)" Version="[$Version]" />
  </ItemGroup>
</Project>
"@ | Set-Content (Join-Path $project.Directory.FullName 'Consumer.csproj')
        }

        # Compile the real offline scenario against the installed package, not the sample project.
        Copy-Item -Path (Join-Path $repo 'samples/01-HelloSwarm/*.cs') -Destination $console
        $consoleProject = Join-Path $console.FullName 'Consumer.csproj'
        dotnet restore $consoleProject --configfile $config --packages $cache
        $output = dotnet run --project $consoleProject -c Release --no-restore
        if ($output -notcontains 'Status: Completed') { throw "Offline package consumer failed on $target." }
        Write-Host "Console ($target): $($output[-1])"

        @'
using Consumer;
using ElBruno.MAF.Swarm.Dashboard;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddSwarmDashboard();

var app = builder.Build();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
'@ | Set-Content (Join-Path $web.FullName 'Program.cs')
        @'
@page "/"
@using ElBruno.MAF.Swarm
@using ElBruno.MAF.Swarm.Dashboard
@using ElBruno.MAF.Swarm.Dashboard.Components

<!DOCTYPE html>
<html lang="en">
<head>
    <base href="/" />
    <link rel="stylesheet" href="@Assets["_content/ElBruno.MAF.Swarm.Dashboard/swarm-dashboard.css"]" />
</head>
<body>
    <SwarmStudioDashboard Scenario="Scenario" />
</body>
</html>

@code {
    private static readonly SwarmStudioScenario Scenario = new(
        $"Package consumer: {typeof(SwarmBuilder).Name}",
        [new("worker", "Consumer Bee", "Worker", SwarmDashboardImages.WriterBee)],
        _ => throw new InvalidOperationException("This smoke test only renders the dashboard."));
}
'@ | Set-Content (Join-Path $web.FullName 'App.razor')
        $webProject = Join-Path $web.FullName 'Consumer.csproj'
        $publish = Join-Path $web.FullName 'published'
        dotnet restore $webProject --configfile $config --packages $cache
        dotnet publish $webProject -c Release --no-restore -o $publish

        $stdout = Join-Path $web.FullName 'stdout.log'
        $stderr = Join-Path $web.FullName 'stderr.log'
        $process = Start-Process dotnet -ArgumentList 'Consumer.dll', '--urls', 'http://127.0.0.1:0' `
            -WorkingDirectory $publish -RedirectStandardOutput $stdout -RedirectStandardError $stderr -PassThru
        try {
            $deadline = [DateTime]::UtcNow.AddSeconds(30)
            $url = $null
            do {
                if ($process.HasExited) { throw "Blazor host exited: $(Get-Content $stderr -Raw)" }
                $match = Select-String -LiteralPath $stdout -Pattern 'Now listening on: (http://127\.0\.0\.1:\d+)'
                if ($match) { $url = [uri]$match.Matches[0].Groups[1].Value; break }
                Start-Sleep -Milliseconds 200
            } until ([DateTime]::UtcNow -ge $deadline)
            if (-not $url) { throw "Blazor host did not start: $(Get-Content $stdout -Raw)" }

            $page = Invoke-WebRequest $url
            if ($page.StatusCode -ne 200 -or $page.Content -notmatch 'sd-studio--presentation' -or
                $page.Content -notmatch 'Package consumer: SwarmBuilder' -or $page.Content -notmatch 'Consumer Bee') {
                throw "Dashboard did not render on $target."
            }

            $assets = @{}
            foreach ($match in [regex]::Matches($page.Content, '(?:href|src)="(_content/[^"]+)"')) {
                $assets[$match.Groups[1].Value] = $null
            }
            if (-not ($assets.Keys -match 'swarm-dashboard.*\.css$') -or -not ($assets.Keys -match 'swarm-studio-logo\.png$')) {
                throw 'Expected packaged assets in the rendered page.'
            }
            foreach ($image in 'bee-coordinator', 'bee-default', 'bee-researcher', 'bee-reviewer', 'bee-writer', 'swarm-studio-logo') {
                $assets["_content/$dashboard/images/$image.png"] = $null
            }
            $assets["_content/$dashboard/swarm-dashboard.js"] = $null
            $mimeTypes = @{ '.css' = 'text/css'; '.js' = 'javascript'; '.png' = 'image/png' }
            foreach ($asset in $assets.Keys) {
                $response = Invoke-WebRequest ([uri]::new($url, $asset))
                if ($response.StatusCode -ne 200 -or $response.RawContentLength -eq 0 -or
                    $response.Headers['Content-Type'] -notmatch $mimeTypes[[IO.Path]::GetExtension($asset)]) {
                    throw "Asset not served correctly: $asset ($target)."
                }
            }
            Write-Host "Blazor ($target): dashboard rendered; all $($assets.Count) asset requests returned HTTP 200."
        }
        finally {
            if (-not $process.HasExited) { Stop-Process -Id $process.Id }
            $process.WaitForExit()
            $process.Dispose()
        }
    }

    foreach ($id in $core, $dashboard) {
        $name = $id.ToLowerInvariant()
        $installed = Join-Path $cache "$name/$($Version.ToLowerInvariant())/$name.$($Version.ToLowerInvariant()).nupkg"
        if ((Get-FileHash $installed).Hash -ne (Get-FileHash (Join-Path $feed.FullName "$id.$Version.nupkg")).Hash) {
            throw "Consumer did not install the new $id package."
        }
    }
}
finally {
    Pop-Location
    $scratch.Delete($true)
}
