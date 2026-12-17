<#
.SYNOPSIS
    Builds DOSBox W11 into a ready-to-run folder (and zip) on Windows.

.EXAMPLE
    ./scripts/build.ps1                 # self-contained, includes DOSBox Staging
    ./scripts/build.ps1 -NoEngine       # without bundling the engine
    ./scripts/build.ps1 -FrameworkDependent   # small exe, needs the .NET 8 Desktop Runtime
#>
param(
    [string] $Output = "publish/DOSBoxW11",
    [switch] $NoEngine,
    [switch] $FrameworkDependent
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
Set-Location (Split-Path $PSScriptRoot -Parent)

dotnet test tests/DosBoxW11.Core.Tests -c Release
if ($LASTEXITCODE -ne 0) { throw "Tests failed" }

$selfContained = if ($FrameworkDependent) { "false" } else { "true" }
dotnet publish src/DosBoxW11.App -c Release -r win-x64 --self-contained $selfContained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=$selfContained `
    -p:DebugType=none -o $Output
if ($LASTEXITCODE -ne 0) { throw "Publish failed" }

if (-not $NoEngine) {
    & "$PSScriptRoot/fetch-engine.ps1" -Destination (Join-Path $Output "engine")
}

$zip = "$Output.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$Output/*" -DestinationPath $zip
Write-Host "Done: $Output (and $zip)"
