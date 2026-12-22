# StorageMechanism one-shot release pipeline:
#   build + deploy -> check.ps1 -Strict -> TestD0Ledger -> git push (+tags) -> optional gh release -> optional steamcmd upload
# Usage:
#   powershell -ExecutionPolicy Bypass -File publish.ps1 -Version v1.0.2 -Notes "Release notes" [-SteamUser <user>] [-SkipGitHub] [-SkipSteam]
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Notes = "Automated release",
    [string]$SteamUser = "",
    [switch]$SkipGitHub,
    [switch]$SkipSteam
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Set-Location $root

Write-Host "=== 1. Build & Deploy ==="
& powershell -ExecutionPolicy Bypass -File (Join-Path $root 'build.ps1')
if ($LASTEXITCODE -ne 0) { throw "build.ps1 failed" }

Write-Host "=== 2. Strict Static & Harmony Check ==="
& powershell -ExecutionPolicy Bypass -File (Join-Path $root 'check.ps1') -Strict
if ($LASTEXITCODE -ne 0) { throw "check.ps1 -Strict failed" }

Write-Host "=== 3. D0 Conservation Unit Tests ==="
Copy-Item (Join-Path $root 'Assemblies\StorageMechanism.dll') (Join-Path $root '_dev\scratch\StorageMechanism.dll') -Force
& dotnet (Join-Path $root '_dev\scratch\TestD0Ledger.exe')
if ($LASTEXITCODE -ne 0) { throw "TestD0Ledger failed" }

if (-not $SkipGitHub) {
    Write-Host "=== 4. Git Tag & Push to GitHub ==="
    & git tag -f $Version
    if ($LASTEXITCODE -ne 0) { throw "git tag failed" }
    & git push -u origin main --tags
    if ($LASTEXITCODE -ne 0) { throw "git push failed" }

    if (Get-Command gh -ErrorAction SilentlyContinue) {
        $zip = Join-Path $root ("_dev\scratch\StorageMechanism-" + $Version + ".zip")
        if (Test-Path $zip) { Remove-Item $zip -Force }
        Compress-Archive -Path 'C:\Program Files (x86)\Steam\steamapps\common\RimWorld\Mods\StorageMechanism\*' -DestinationPath $zip
        & gh release create $Version $zip --title ("The Storage Mechanism " + $Version) --notes $Notes
        if ($LASTEXITCODE -ne 0) { Write-Host "WARN: gh release create exited $LASTEXITCODE (run 'gh auth login' if not signed in)." }
    }
}

if (-not $SkipSteam) {
    $sc = Get-Command steamcmd -ErrorAction SilentlyContinue
    if ($sc -and -not [string]::IsNullOrWhiteSpace($SteamUser)) {
        Write-Host "=== 5. Steam Workshop Upload (ID 3860955247) ==="
        $vdf = Join-Path $root '_dev\tools\workshop.vdf'
        $vdfText = Get-Content $vdf -Raw -Encoding UTF8
        $safeNotes = $Notes.Replace('"', "'")
        $vdfText = [regex]::Replace($vdfText, '"changenote"\s+"[^"]*"', "`"changenote`"`t`t`"$safeNotes`"")
        Set-Content $vdf $vdfText -Encoding UTF8
        & $sc.Source +login $SteamUser +workshop_build_item $vdf +quit
        if ($LASTEXITCODE -ne 0) { throw "steamcmd upload failed" }
    } else {
        Write-Host "SKIP SteamCMD (pass -SteamUser <name> after installing steamcmd, or upload via RimWorld Mods menu)."
    }
}

Write-Host "PUBLISH COMPLETE: $Version"
