<#
.SYNOPSIS
    Downloads the latest DOSBox Staging release for Windows into a folder.

.DESCRIPTION
    Used by the build to place DOSBox Staging next to DOSBoxW11.exe (in an "engine" folder),
    so the packaged launcher works out of the box. The launcher can also download the engine
    itself from Settings, so this step is optional.

.EXAMPLE
    ./scripts/fetch-engine.ps1 -Destination publish/DOSBoxW11/engine
#>
param(
    [Parameter(Mandatory = $true)] [string] $Destination,
    [string] $Architecture = "x64"
)

$ErrorActionPreference = "Stop"
# Windows PowerShell 5.1: the progress bar makes large downloads very slow, and older systems default to old TLS.
$ProgressPreference = "SilentlyContinue"
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$fallback = "https://github.com/dosbox-staging/dosbox-staging/releases/download/v0.83.1/dosbox-staging-windows-x64-v0.83.1.zip"
$headers = @{ "User-Agent" = "DOSBoxW11-build" }
if ($env:GITHUB_TOKEN) { $headers["Authorization"] = "Bearer $env:GITHUB_TOKEN" }

$url = $fallback
try {
    $release = Invoke-RestMethod -UseBasicParsing -Uri "https://api.github.com/repos/dosbox-staging/dosbox-staging/releases/latest" -Headers $headers
    $asset = $release.assets |
        Where-Object { $_.name -like "*windows*$Architecture*.zip" -and $_.name -notlike "*debug*" } |
        Select-Object -First 1
    if ($asset) {
        $url = $asset.browser_download_url
        Write-Host "Latest DOSBox Staging: $($release.tag_name)"
    }
}
catch {
    Write-Warning "Could not query the latest release, using $fallback"
}

$zip = Join-Path ([IO.Path]::GetTempPath()) "dosbox-staging.zip"
$extract = Join-Path ([IO.Path]::GetTempPath()) ("dosbox-staging-" + [Guid]::NewGuid().ToString("N"))
Write-Host "Downloading $url"
Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $zip -Headers @{ "User-Agent" = "DOSBoxW11-build" }
# .NET directly instead of Expand-Archive: that cmdlet breaks when Windows PowerShell picks up the
# PowerShell 7 version of its module ("Cannot find an overload for ExtractToDirectory").
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::ExtractToDirectory($zip, $extract)

# The archive contains a single top-level folder (dosbox-staging-vX.Y.Z); flatten it.
$root = Get-ChildItem $extract
if ($root.Count -eq 1 -and $root[0].PSIsContainer) { $source = $root[0].FullName } else { $source = $extract }

New-Item -ItemType Directory -Force -Path $Destination | Out-Null
$target = Join-Path $Destination "staging"
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
Move-Item $source $target
Remove-Item $zip -Force
if (Test-Path $extract) { Remove-Item $extract -Recurse -Force }

if (-not (Test-Path (Join-Path $target "dosbox.exe"))) { throw "dosbox.exe was not found in the download." }
Write-Host "DOSBox Staging installed to $target"
