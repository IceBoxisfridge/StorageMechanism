# Build, run automated checks, then git commit + tag for a completed step.
# Usage: powershell -ExecutionPolicy Bypass -File commit-step.ps1 -Step S1 -Message "port core" [-SkipBuild]
param(
    [Parameter(Mandatory = $true)][string]$Step,
    [Parameter(Mandatory = $true)][string]$Message,
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

# Ensure git is resolvable even in shells started before MinGit install
$git = (Get-Command git -ErrorAction SilentlyContinue).Source
if (-not $git) {
    $git = Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\Git.MinGit*" -Recurse -Filter 'git.exe' -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $git) { Write-Host 'ERROR: git.exe not found'; exit 1 }

if (-not $SkipBuild) {
    powershell -ExecutionPolicy Bypass -File (Join-Path $root 'build.ps1') -NoDeploy
    if ($LASTEXITCODE -ne 0) { Write-Host 'ABORT: build failed, not committing.'; exit 1 }
}

powershell -ExecutionPolicy Bypass -File (Join-Path $root 'check.ps1')
if ($LASTEXITCODE -ne 0) { Write-Host 'ABORT: check.ps1 reported FAIL, not committing.'; exit 1 }

& $git add -A
$status = @(& $git status --porcelain)
if ($status.Count -eq 0) {
    Write-Host 'No file changes to commit.'
} else {
    & $git commit -m "[$Step] $Message"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

$tag = "step-$Step"
& $git tag -f $tag
$sha = (& $git rev-parse --short HEAD).Trim()
Write-Host "GIT OK: commit=$sha tag=$tag (rollback: git reset --hard $tag)"
exit 0
