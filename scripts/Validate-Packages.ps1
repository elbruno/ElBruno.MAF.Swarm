param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [Parameter(Mandatory)][string]$Version
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Reflection.Metadata
$core = 'ElBruno.MAF.Swarm'
$dashboard = "$core.Dashboard"
$ids = $core, $dashboard
$targets = 'net10.0', 'net11.0'
$packageVersion = ($Version -split '\+', 2)[0]
$expectedAssemblyVersion = [version](($packageVersion -split '-', 2)[0] + '.0')
$expectedFiles = @(foreach ($id in $ids) { "$id.$packageVersion.nupkg"; "$id.$packageVersion.snupkg" })
$actualFiles = @(Get-ChildItem -LiteralPath $PackageDirectory -File | Where-Object { $_.Extension -in '.nupkg', '.snupkg' })
if (@(Compare-Object $expectedFiles $actualFiles.Name).Count -ne 0) {
    throw 'Expected exactly the two release packages and their symbol packages. Use an empty output directory.'
}

$scratch = [IO.Directory]::CreateTempSubdirectory('swarm-package-')
try {
    foreach ($id in $ids) {
        $file = Get-Item -LiteralPath (Join-Path $PackageDirectory "$id.$packageVersion.nupkg")
        $archive = [IO.Compression.ZipFile]::OpenRead($file.FullName)
        $symbols = [IO.Compression.ZipFile]::OpenRead((Join-Path $PackageDirectory "$id.$packageVersion.snupkg"))
        try {
            $reader = [IO.StreamReader]::new($archive.GetEntry("$id.nuspec").Open())
            try { $nuspec = ([xml]$reader.ReadToEnd()).package.metadata }
            finally { $reader.Dispose() }

            if ($nuspec.id -cne $id -or $nuspec.version -cne $Version -or $nuspec.license.'#text' -cne 'MIT' -or
                $nuspec.projectUrl -cne 'https://github.com/elbruno/ElBruno.MAF.Swarm' -or
                $nuspec.repository.url -cne $nuspec.projectUrl -or $nuspec.repository.type -cne 'git' -or
                -not $nuspec.repository.commit -or -not $nuspec.authors -or -not $nuspec.description -or -not $nuspec.tags) {
                throw "Incorrect NuGet metadata for $id."
            }

            $required = @('LICENSE', 'README.md', 'swarm-nuget-icon.png')
            if ($nuspec.readme -cne 'README.md' -or $nuspec.icon -cne 'swarm-nuget-icon.png') {
                throw "Incorrect README or icon metadata for $id."
            }

            foreach ($target in $targets) {
                $path = "lib/$target/$id"
                $required += "$path.dll", "$path.xml"
                $pdb = $symbols.GetEntry("$path.pdb")
                if (-not $pdb) { throw "Missing $path.pdb." }
                $stream = [IO.MemoryStream]::new()
                $entry = $pdb.Open()
                try { $entry.CopyTo($stream) }
                finally { $entry.Dispose() }
                $stream.Position = 0
                $provider = [System.Reflection.Metadata.MetadataReaderProvider]::FromPortablePdbStream($stream)
                try {
                    $reader = $provider.GetMetadataReader()
                    $sourceLink = foreach ($handle in $reader.CustomDebugInformation) {
                        $debug = $reader.GetCustomDebugInformation($handle)
                        if ($reader.GetGuid($debug.Kind) -eq 'CC110556-A091-4D38-9FEC-25AB9A351A6A') {
                            [Text.Encoding]::UTF8.GetString($reader.GetBlobBytes($debug.Value)) | ConvertFrom-Json -AsHashtable
                        }
                    }
                    $expectedUrl = "https://raw.githubusercontent.com/elbruno/ElBruno.MAF.Swarm/$($nuspec.repository.commit)/*"
                    if ($expectedUrl -notin $sourceLink.documents.Values) { throw "$path.pdb is missing the repository Source Link mapping." }
                }
                finally { $provider.Dispose() }

                $assembly = Join-Path $scratch.FullName "$id-$target.dll"
                [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry("$path.dll"), $assembly)
                $actualVersion = [Reflection.AssemblyName]::GetAssemblyName($assembly).Version
                if ($actualVersion -ne $expectedAssemblyVersion) { throw "$path.dll has assembly version $actualVersion." }

                $group = $nuspec.dependencies.group | Where-Object { $_.targetFramework -eq $target }
                $dependencies = if ($id -eq $core) {
                    'Microsoft.Agents.AI', 'Microsoft.Extensions.AI'
                } elseif ($target -eq 'net10.0') {
                    $core, 'Markdig'
                } else {
                    $core, 'Markdig', 'Microsoft.AspNetCore.Components.Web'
                }
                if (-not $group -or @(Compare-Object $dependencies $group.dependency.id).Count -ne 0) {
                    throw "Unexpected dependencies for $id ($target)."
                }
                if ($id -eq $dashboard -and ($group.dependency | Where-Object id -eq $core).version -ne $packageVersion) {
                    throw "Dashboard does not depend on core $packageVersion ($target)."
                }
                Write-Host "$id ($target): assembly $actualVersion; $($group.dependency.ForEach({ "$($_.id) $($_.version)" }) -join ', ')"
            }

            if ($id -eq $dashboard) {
                $required += 'staticwebassets/swarm-dashboard.css', 'staticwebassets/swarm-dashboard.js'
                $required += 'coordinator', 'default', 'researcher', 'reviewer', 'writer' |
                    ForEach-Object { "staticwebassets/images/bee-$_.png" }
                $required += 'staticwebassets/images/swarm-studio-logo.png'
            }
            foreach ($path in $required) {
                if (-not $archive.GetEntry($path)) { throw "$id is missing $path." }
            }
            Write-Host "$($file.Name): $($file.Length) bytes"
        }
        finally {
            $symbols.Dispose()
            $archive.Dispose()
        }
    }
}
finally {
    $scratch.Delete($true)
}
