# StorageMechanism automated static & structural checks (zero AI tokens).
# Usage: powershell -ExecutionPolicy Bypass -File check.ps1 [-CheckLog] [-Strict]
param(
    [switch]$CheckLog,
    [switch]$Strict
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fails = [System.Collections.Generic.List[string]]::new()
$warns = [System.Collections.Generic.List[string]]::new()

function Add-Fail([string]$msg) { $fails.Add($msg) }
function Add-Warn([string]$msg) { $warns.Add($msg) }

# 1. C# line count (<= 500 lines per file) & unfinished markers & CE isolation
$csFiles = @(Get-ChildItem (Join-Path $root 'Source') -Recurse -Filter *.cs -ErrorAction SilentlyContinue)
$todoHits = 0
foreach ($f in $csFiles) {
    $rel = $f.FullName.Substring($root.Length + 1)
    $lines = @(Get-Content $f.FullName -Encoding UTF8)
    if ($lines.Count -gt 500) {
        $msg = "LINE_LIMIT: $rel has $($lines.Count) lines (>500)"
        if ($Strict) { Add-Fail $msg } else { Add-Warn $msg }
    }
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $ln = $lines[$i]
        if ($ln -match '\b(TODO|FIXME|HACK)\b|NotImplementedException') {
            $todoHits++
            if ($todoHits -le 15) {
                Add-Warn ("UNFINISHED: {0}:{1}: {2}" -f $rel, ($i + 1), $ln.Trim())
            }
        }
        if ($f.Name -notmatch 'CombatExtended' -and $ln -match '\bCombatExtended\b') {
            Add-Fail ("CE_LEAK: {0}:{1} references CombatExtended outside Compat_CombatExtended.cs" -f $rel, ($i + 1))
        }
        if ($ln -match '\bnamespace\s+VoidVault\b') {
            Add-Fail ("LEFTOVER_NS: {0}:{1} still uses namespace VoidVault" -f $rel, ($i + 1))
        }
    }
}
if ($todoHits -gt 15) { Add-Warn "UNFINISHED: ... and $($todoHits - 15) more hits" }

# 2. XML well-formedness & defName prefix/duplicate check
$xmlDirs = @('About', 'Defs', 'Languages', 'Patches') | ForEach-Object { Join-Path $root $_ } | Where-Object { Test-Path $_ }
$xmlFiles = @($xmlDirs | ForEach-Object { Get-ChildItem $_ -Recurse -Filter *.xml -ErrorAction SilentlyContinue })
$seenDefs = @{}
foreach ($xf in $xmlFiles) {
    $rel = $xf.FullName.Substring($root.Length + 1)
    try {
        [xml]$doc = Get-Content $xf.FullName -Raw -Encoding UTF8
    } catch {
        Add-Fail "XML_SYNTAX: $rel -> $($_.Exception.Message)"
        continue
    }
    if ($rel -like 'Defs\*') {
        $defNodes = $doc.SelectNodes('//defName')
        foreach ($dn in $defNodes) {
            $val = $dn.InnerText.Trim()
            if (-not $val) { continue }
            $parentTag = $dn.ParentNode.Name
            $key = "$parentTag::$val"
            if ($seenDefs.ContainsKey($key)) {
                Add-Fail "DUP_DEFNAME: $key in $rel (already in $($seenDefs[$key]))"
            } else {
                $seenDefs[$key] = $rel
            }
            if ($val -match '^(VV_|MS_)') {
                Add-Fail "LEFTOVER_DEF: $val in $rel still has VV_/MS_ prefix"
            } elseif ($val -notmatch '^SM_') {
                Add-Warn "PREFIX: $parentTag '$val' in $rel does not start with SM_"
            }
        }
    }
}

# 3. Localization Keyed parity across zh-TW / zh-CN / en (when Languages exists)
$langRoot = Join-Path $root 'Languages'
if (Test-Path $langRoot) {
    $langs = @('ChineseTraditional', 'ChineseSimplified', 'English')
    $keySets = @{}
    foreach ($lg in $langs) {
        $kDir = Join-Path $langRoot "$lg\Keyed"
        $set = [System.Collections.Generic.HashSet[string]]::new()
        if (Test-Path $kDir) {
            foreach ($kf in Get-ChildItem $kDir -Filter *.xml -ErrorAction SilentlyContinue) {
                try {
                    [xml]$kd = Get-Content $kf.FullName -Raw -Encoding UTF8
                    if ($kd.LanguageData) {
                        foreach ($node in $kd.LanguageData.ChildNodes) {
                            if ($node.NodeType -eq [System.Xml.XmlNodeType]::Element) {
                                [void]$set.Add($node.Name)
                            }
                        }
                    }
                } catch {}
            }
        }
        $keySets[$lg] = $set
    }
    $allKeys = [System.Collections.Generic.HashSet[string]]::new()
    foreach ($lg in $langs) { $allKeys.UnionWith($keySets[$lg]) }
    if ($allKeys.Count -gt 0) {
        foreach ($lg in $langs) {
            $missing = @($allKeys | Where-Object { -not $keySets[$lg].Contains($_) })
            if ($missing.Count -gt 0) {
                $sample = ($missing | Select-Object -First 5) -join ', '
                Add-Warn "L10N_MISSING: $lg missing $($missing.Count) keys ($sample)"
            }
        }
    }
}

# 4. Optional Player.log check
if ($CheckLog) {
    $logPath = Join-Path $env:USERPROFILE 'AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log'
    if (Test-Path $logPath) {
        $smLines = @(Select-String -Path $logPath -Pattern 'StorageMechanism' -SimpleMatch)
        $loaded = @($smLines | Where-Object { $_.Line -match '\[StorageMechanism\] loaded' })
        $logErrs = @($smLines | Where-Object { $_.Line -match 'ERROR|Exception|Failed' })
        if ($loaded.Count -gt 0) {
            Write-Host ("LOG_LOAD: " + $loaded[-1].Line.Trim())
        } else {
            Add-Warn "LOG_LOAD: No '[StorageMechanism] loaded' line found in Player.log (game not restarted yet?)"
        }
        foreach ($e in ($logErrs | Select-Object -First 5)) {
            Add-Fail ("LOG_ERR: L{0}: {1}" -f $e.LineNumber, $e.Line.Trim())
        }
    } else {
        Add-Warn "LOG_MISSING: Player.log not found"
    }
}

# 4.5. Optional headless Harmony verification via tools\VerifySM.exe
$verifyExe = Join-Path $root 'tools\VerifySM.exe'
$dllPath   = Join-Path $root 'Assemblies\StorageMechanism.dll'
if ((Test-Path $verifyExe) -and (Test-Path $dllPath)) {
    $ErrorActionPreference = 'Continue'
    $vOut = & dotnet $verifyExe $dllPath 2>&1 | ForEach-Object { "$_" }
    $vCode = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    $pLine = ($vOut | Where-Object { $_ -match '^HARMONY_PATCHES=' } | Select-Object -First 1)
    if ($vCode -ne 0) {
        Add-Fail ("HARMONY_VERIFY: VerifySM exited $vCode ($pLine)")
    } elseif ($pLine) {
        Write-Host $pLine
    }
}

# 5. Summary
Write-Host ("CHECK SUMMARY: {0} .cs, {1} .xml, {2} defs | {3} FAIL, {4} WARN" -f $csFiles.Count, $xmlFiles.Count, $seenDefs.Count, $fails.Count, $warns.Count)
foreach ($f in $fails) { Write-Host "  [FAIL] $f" }
foreach ($w in $warns) { Write-Host "  [WARN] $w" }

if ($fails.Count -gt 0) { exit 1 }
exit 0
