# Writes a report about the games that still need installing, to find out why
# automatic installs fail. It only reads files; nothing is changed.
#
# Usage:  powershell -ExecutionPolicy Bypass -File scripts\install-report.ps1
# Output: install-report.txt in the current folder.

param([int]$Max = 6)

$ErrorActionPreference = "Continue"
$data = Join-Path $env:LOCALAPPDATA "DOSBoxW11"
$library = Join-Path $data "library.json"
$out = Join-Path (Get-Location) "install-report.txt"
$lines = New-Object System.Collections.Generic.List[string]

function Add([string]$text) { $lines.Add($text) }

function Get-ExeKind([string]$path) {
    try {
        $bytes = [System.IO.File]::ReadAllBytes($path)
        if ($bytes.Length -lt 64 -or $bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) { return "not MZ" }
        $nh = [BitConverter]::ToInt32($bytes, 0x3C)
        if ($nh -lt 64 -or $nh -gt $bytes.Length - 0x60) { return "DOS" }
        $sig = [System.Text.Encoding]::ASCII.GetString($bytes, $nh, 2)
        if ($sig -eq "PE") { return "PE subsystem " + [BitConverter]::ToUInt16($bytes, $nh + 24 + 68) }
        if ($sig -eq "NE") { return "NE os " + $bytes[$nh + 0x36] }
        return "DOS ($sig)"
    }
    catch { return "unreadable: " + $_.Exception.Message }
}

if (-not (Test-Path $library)) {
    Write-Host "Library not found: $library"
    exit 1
}

$games = (Get-Content $library -Raw | ConvertFrom-Json).Games
$pending = @($games | Where-Object { $_.Status -eq "NeedsInstall" })
Add "Games: $($games.Count)  Need installing: $($pending.Count)"
Add ""

foreach ($g in ($pending | Select-Object -First $Max)) {
    Add "=== $($g.Title)"
    Add "Source folder : $($g.InstallSourceFolder)"
    Add "Install images: $(@($g.InstallImages) -join ' | ')"
    Add "Media         : $($g.InstallMedia)"
    Add "Installer     : $($g.InstallerExecutable)"
    Add "Game folder   : $($g.GameFolder)"
    Add "Windows game  : $($g.IsWindowsGame)   Failed: $($g.AutoInstallFailed)"
    Add "Note          : $($g.AutoInstallNote)"

    if ($g.InstallSourceFolder -and $g.InstallerExecutable) {
        $exe = Join-Path $g.InstallSourceFolder $g.InstallerExecutable
        if (Test-Path -LiteralPath $exe) { Add "Installer file: found, $(Get-ExeKind $exe)" }
        else { Add "Installer file: NOT FOUND ($exe)" }
    }

    if ($g.GameFolder -and (Test-Path -LiteralPath $g.GameFolder)) {
        $n = @(Get-ChildItem -LiteralPath $g.GameFolder -Recurse -File -ErrorAction SilentlyContinue).Count
        Add "Files in game folder: $n"
    }

    $source = $g.InstallSourceFolder
    if (-not $source -and @($g.InstallImages).Count -gt 0) { $source = Split-Path -Parent @($g.InstallImages)[0] }
    if ($source -and (Test-Path -LiteralPath $source)) {
        Add "Contents (2 levels):"
        Get-ChildItem -LiteralPath $source -ErrorAction SilentlyContinue | Select-Object -First 40 | ForEach-Object {
            if ($_.PSIsContainer) {
                Add "  [$($_.Name)]"
                Get-ChildItem -LiteralPath $_.FullName -ErrorAction SilentlyContinue | Select-Object -First 15 | ForEach-Object {
                    Add ("    " + $(if ($_.PSIsContainer) { "[$($_.Name)]" } else { "$($_.Name)  $($_.Length)" }))
                }
            }
            else {
                $kind = if ($_.Extension -eq ".exe") { "  " + (Get-ExeKind $_.FullName) } else { "" }
                Add "  $($_.Name)  $($_.Length)$kind"
            }
        }
    }

    $conf = Join-Path $data ("configs\" + $g.Id + "-install.conf")
    if (Test-Path -LiteralPath $conf) {
        Add "Autoexec:"
        $inAuto = $false
        foreach ($l in Get-Content -LiteralPath $conf) {
            if ($l -match '^\[autoexec\]') { $inAuto = $true; continue }
            if ($inAuto) {
                if ($l -match '^autotype') { $l = ($l -split ' enter')[0] + " enter ..." }
                Add "  $l"
            }
        }
    }

    Add ""
}

$lines | Set-Content -Path $out -Encoding UTF8
Write-Host "Report written to $out"
