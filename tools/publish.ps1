# Builds PSysExplorer.exe (one file; needs the .NET 10 Desktop Runtime) into dist\.
#   pwsh tools/publish.ps1
#   pwsh tools/publish.ps1 -CopyTo C:\tools     also copies the exe to that folder
param([string] $CopyTo)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$dist = Join-Path $root 'dist'

dotnet publish (Join-Path $root 'src\PSysExplorer') -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true -p:DebugType=None -o $dist
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

$exe = Join-Path $dist 'PSysExplorer.exe'
if ($CopyTo) { $exe = Copy-Item $exe $CopyTo -PassThru }
Get-Item $exe
