# Builds PSysExplorer.exe (one file; needs the .NET 10 Desktop Runtime) into dist\.
#   pwsh tools/publish.ps1
#   pwsh tools/publish.ps1 -CopyTo C:\tools     also copies the exe to that folder
# The version comes from the latest Git tag v*: 1.0.1, or 1.0.1+3 when there are 3 commits after the tag.
param([string] $CopyTo)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$dist = Join-Path $root 'dist'

$version = '0.0.0'
$tag = git -C $root describe --tags --long --match 'v[0-9]*' 2>$null
if ($tag -match '^v(.+)-(\d+)-g[0-9a-f]+$') {
    $version = $Matches[1]
    if ($Matches[2] -ne '0') { $version += "+$($Matches[2])" }
}
else { Write-Warning "No Git tag v* was found; the version is $version." }

dotnet publish (Join-Path $root 'src\PSysExplorer') -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true -p:DebugType=None "-p:Version=$version" -o $dist
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

$exe = Join-Path $dist 'PSysExplorer.exe'
if ($CopyTo) { $exe = Copy-Item $exe $CopyTo -PassThru }
Get-Item $exe
