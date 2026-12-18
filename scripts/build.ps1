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

# The published exe can't be replaced while the launcher is open.
$exe = [System.IO.Path]::GetFullPath((Join-Path $Output "DOSBoxW11.exe"))
$running = Get-Process -Name DOSBoxW11 -ErrorAction SilentlyContinue | Where-Object {
    try { $_.Path -and ([System.IO.Path]::GetFullPath($_.Path) -eq $exe) } catch { $false }
}
if ($running) {
    Write-Host ""
    Write-Host "DOSBox W11 is open. Close it (and any game it is running), then build again." -ForegroundColor Yellow
    Write-Host ""
    throw "DOSBox W11 is still running"
}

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

# DOS game database (libretro-database, CC BY-SA 4.0) so games are recognised offline.
# The launcher refreshes its own copy monthly; a failed download here is not fatal.
$gamedb = Join-Path $Output "gamedb"
New-Item -ItemType Directory -Force -Path $gamedb | Out-Null
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -UseBasicParsing -Uri "https://raw.githubusercontent.com/libretro/libretro-database/master/dat/DOS.dat" `
        -OutFile (Join-Path $gamedb "DOS.dat") -Headers @{ "User-Agent" = "DOSBoxW11-build" }
    Set-Content -Path (Join-Path $gamedb "README.txt") -Encoding ASCII -Value @(
        "DOS.dat is the DOS game database of the libretro-database project:",
        "https://github.com/libretro/libretro-database (dat/DOS.dat)",
        "Licensed under Creative Commons Attribution-ShareAlike 4.0 International:",
        "https://creativecommons.org/licenses/by-sa/4.0/",
        "It is distributed unmodified. DOSBox W11 uses it to recognise games and downloads a newer copy monthly.")
    Write-Host "Bundled the DOS game database"
}
catch {
    Write-Warning "Could not download the DOS game database; the launcher will download it on first use."
}

$zip = "$Output.zip"
if (Test-Path $zip) { Remove-Item $zip }
# .NET directly instead of Compress-Archive (see fetch-engine.ps1).
# The user's own data that may sit next to the exe (Repository, portable Data) is left out.
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = (Resolve-Path $Output).Path.TrimEnd('\')
$zipPath = Join-Path (Resolve-Path (Split-Path $zip -Parent)).Path (Split-Path $zip -Leaf)
$archive = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in Get-ChildItem -Path $root -Recurse -File) {
        $relative = $file.FullName.Substring($root.Length + 1)
        if ($relative -match '^(Repository|Data)[\\/]') { continue }
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $relative.Replace('\', '/')) | Out-Null
    }
}
finally {
    $archive.Dispose()
}
Write-Host "Done: $Output (and $zip)"
