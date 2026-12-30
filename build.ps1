# StorageMechanism one-shot build: compile -> (optional) deploy. Prints only errors / summary.
# Usage:  powershell -ExecutionPolicy Bypass -File build.ps1 [-NoDeploy]
param([switch]$NoDeploy)

$ErrorActionPreference = 'Stop'
$root   = $PSScriptRoot
$csc    = Join-Path (Split-Path $root -Parent) 'toolchain\roslyn\pkg\tasks\netcore\bincore\csc.dll'
if (-not (Test-Path $csc)) { $csc = 'C:\Users\User\Desktop\ai\FIX\tools\roslyn\pkg\tasks\netcore\bincore\csc.dll' }
$rsp    = Join-Path $root 'Source\refs.rsp'
$outDll = Join-Path $root 'Assemblies\StorageMechanism.dll'
$modDir = 'C:\Program Files (x86)\Steam\steamapps\common\RimWorld\Mods\StorageMechanism'

New-Item -ItemType Directory -Force (Split-Path $outDll) | Out-Null
$src = @(Get-ChildItem (Join-Path $root 'Source') -Recurse -Filter *.cs | ForEach-Object { $_.FullName })
if ($src.Count -eq 0) { Write-Host 'BUILD FAILED: no .cs files'; exit 1 }

$ErrorActionPreference = 'Continue'
$log = & dotnet $csc -nologo -optimize+ -target:library "-out:$outDll" "@$rsp" $src 2>&1 | ForEach-Object { "$_" }
$code = $LASTEXITCODE
$ErrorActionPreference = 'Stop'

$errs  = @($log | Where-Object { $_ -match ': error ' })
$warns = @($log | Where-Object { $_ -match ': warning ' })
if ($code -ne 0 -or $errs.Count -gt 0) {
    $errs | Select-Object -First 30 | ForEach-Object { Write-Host $_.Replace($root + '\', '') }
    if ($errs.Count -eq 0) { $log | Select-Object -Last 15 | ForEach-Object { Write-Host $_ } }
    Write-Host "BUILD FAILED ($($errs.Count) errors)"
    exit 1
}
Write-Host ("BUILD OK: {0:N0} B, {1} files, {2} warnings" -f (Get-Item $outDll).Length, $src.Count, $warns.Count)
$warns | Select-Object -First 10 | ForEach-Object { Write-Host ('  ' + $_.Replace($root + '\', '')) }

if ($NoDeploy) { exit 0 }

# Abort before copying any runtime files if a stale conditional translation would survive /E.
$optionalTarget = Join-Path $modDir 'Optional'
if (Test-Path -LiteralPath $optionalTarget) {
    foreach ($file in Get-ChildItem -LiteralPath $optionalTarget -File -Recurse -Force) {
        $rel = $file.FullName.Substring($modDir.Length + 1)
        if (!(Test-Path -LiteralPath (Join-Path $root $rel) -PathType Leaf)) {
            throw "DEPLOY FAILED: extra optional file $rel. Review it before deploying."
        }
    }
}

foreach ($d in 'About', 'Assemblies', 'Defs', 'Languages', 'Textures', 'Patches', 'Presets', 'Optional') {
    $from = Join-Path $root $d
    $to   = Join-Path $modDir $d
    if (Test-Path $from) {
        # Access denied on a destination directory can produce ERROR 5 with exit code 0.
        $mode = if ($d -eq 'Optional') { '/E' } else { '/MIR' }
        $copyLog = @(robocopy $from $to $mode /R:1 /W:1 /NJH /NJS /NFL /NDL /NP)
        if ($LASTEXITCODE -ge 8 -or ($copyLog -match '\(0x[0-9a-f]{8}\)')) {
            $copyLog | ForEach-Object { Write-Host $_ }
            Write-Host "DEPLOY FAILED: $d (robocopy $LASTEXITCODE)"
            exit 1
        }
    } elseif ($d -ne 'Optional' -and (Test-Path $to)) {
        Remove-Item $to -Recurse -Force
    }
}
$loadFolders = Join-Path $root 'LoadFolders.xml'
if (Test-Path -LiteralPath $loadFolders -PathType Leaf) {
    Copy-Item -LiteralPath $loadFolders -Destination (Join-Path $modDir 'LoadFolders.xml') -Force
}
$deployedDll = Join-Path $modDir 'Assemblies\StorageMechanism.dll'
if ((Get-FileHash -LiteralPath $outDll).Hash -ne (Get-FileHash -LiteralPath $deployedDll).Hash) {
    Write-Host "DEPLOY FAILED: DLL hash mismatch at $deployedDll"
    exit 1
}
& (Join-Path $root '_dev\tools\SyncCheck.ps1') -Project $root -Game $modDir -Strict
Write-Host "DEPLOYED -> $modDir"
exit 0
