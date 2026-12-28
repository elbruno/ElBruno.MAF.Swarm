param(
    [string] $OutputPath = (Join-Path $env:TEMP "ElBruno.MAF.Swarm.website")
)

$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path -Parent $PSScriptRoot

New-Item -ItemType Directory -Force -Path $OutputPath | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $OutputPath "css") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $OutputPath "js") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $OutputPath "assets\images") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $OutputPath "assets\studio") | Out-Null

Copy-Item -LiteralPath (Join-Path $PSScriptRoot "index.html") -Destination $OutputPath -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "css\styles.css") -Destination (Join-Path $OutputPath "css") -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "js\site.js") -Destination (Join-Path $OutputPath "js") -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "js\simulation.js") -Destination (Join-Path $OutputPath "js") -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "assets\social-preview.jpg") -Destination (Join-Path $OutputPath "assets") -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "assets\blog") -Destination (Join-Path $OutputPath "assets\blog") -Recurse -Force

$imageSource = Join-Path $repositoryRoot "src\ElBruno.MAF.Swarm.Dashboard\wwwroot\images"
foreach ($image in "bee-coordinator.png", "bee-researcher.png", "bee-writer.png", "bee-reviewer.png", "swarm-studio-logo.png") {
    $source = Join-Path $imageSource $image
    if (-not (Test-Path -LiteralPath $source)) {
        throw "Required public Dashboard asset not found: $source"
    }
    Copy-Item -LiteralPath $source -Destination (Join-Path $OutputPath "assets\images") -Force
}

Copy-Item -Path (Join-Path $PSScriptRoot "assets\studio\*.webp") -Destination (Join-Path $OutputPath "assets\studio") -Force
$studioSource = Join-Path $repositoryRoot "docs\images"
foreach ($asset in "swarm-studio-presentation.png", "swarm-studio-developer.png", "swarm-studio.gif") {
    $source = Join-Path $studioSource $asset
    if (-not (Test-Path -LiteralPath $source)) {
        throw "Required public Swarm Studio asset not found: $source"
    }
    Copy-Item -LiteralPath $source -Destination (Join-Path $OutputPath "assets\studio") -Force
}

Set-Content -LiteralPath (Join-Path $OutputPath ".nojekyll") -Value "" -NoNewline
Write-Output "Website staged at $OutputPath"
