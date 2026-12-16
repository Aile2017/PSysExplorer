# Builds the release packages of PSysExplorer into dist\.
#   pwsh tools/package/package.ps1 -Version 1.0.0
# Makes two zips, each with the exe and the usage texts:
#   PSysExplorer-<version>-win-x64.zip                  .NET runtime included (runs on any 64-bit Windows)
#   PSysExplorer-<version>-win-x64-runtime-required.zip needs the .NET 10 Desktop Runtime
param(
    [Parameter(Mandatory)] [string] $Version
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$dist = Join-Path $root 'dist'
$project = Join-Path $root 'src\PSysExplorer'

if (Test-Path $dist) { Remove-Item -Recurse -Force $dist }
New-Item -ItemType Directory $dist | Out-Null

$common = @('-c', 'Release', '-r', 'win-x64', '-p:PublishSingleFile=true', '-p:DebugType=None',
            "-p:Version=$Version")
$variants = @(
    @{ Name = "PSysExplorer-$Version-win-x64"
       Args = @('--self-contained', 'true', '-p:IncludeNativeLibrariesForSelfExtract=true',
                '-p:EnableCompressionInSingleFile=true') },
    @{ Name = "PSysExplorer-$Version-win-x64-runtime-required"
       Args = @('--self-contained', 'false') }
)

foreach ($v in $variants) {
    $out = Join-Path $dist $v.Name
    dotnet publish $project @common @($v.Args) -o $out
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $($v.Name)" }

    # The usage texts; {VERSION} is replaced with the version.
    foreach ($name in 'README.txt', 'README.ja.txt') {
        $text = Get-Content -Raw -Encoding utf8 (Join-Path $PSScriptRoot $name)
        $text = $text.Replace('{VERSION}', $Version).Replace("`r`n", "`n").Replace("`n", "`r`n")
        # UTF-8 with BOM so that old Notepad shows the Japanese text correctly.
        [IO.File]::WriteAllText((Join-Path $out $name), $text, [Text.UTF8Encoding]::new($true))
    }
    if (Test-Path (Join-Path $root 'LICENSE')) { Copy-Item (Join-Path $root 'LICENSE') (Join-Path $out 'LICENSE.txt') }

    Compress-Archive -Path (Join-Path $out '*') -DestinationPath "$out.zip"
    Write-Host "Made $out.zip"
}
