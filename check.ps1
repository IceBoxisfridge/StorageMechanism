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

# 3. Localization Keyed & DefInjected parity + placeholder + C# key coverage across zh-TW / zh-CN / en
$langRoot = Join-Path $root 'Languages'
if (Test-Path $langRoot) {
    $langs = @('ChineseTraditional', 'ChineseSimplified', 'English')
    $keyMaps = @{}
    foreach ($lg in $langs) {
        $kDir = Join-Path $langRoot "$lg\Keyed"
        $map = @{}
        if (Test-Path $kDir) {
            foreach ($kf in Get-ChildItem $kDir -Filter *.xml -ErrorAction SilentlyContinue) {
                try {
                    [xml]$kd = Get-Content $kf.FullName -Raw -Encoding UTF8
                    if ($kd.LanguageData) {
                        foreach ($node in $kd.LanguageData.ChildNodes) {
                            if ($node.NodeType -eq [System.Xml.XmlNodeType]::Element) {
                                if ($map.ContainsKey($node.Name)) {
                                    Add-Fail ("L10N_DUP_KEY: duplicate Keyed key '{0}' in {1}" -f $node.Name, $kf.Name)
                                }
                                $map[$node.Name] = $node.InnerText
                            }
                        }
                    }
                } catch {}
            }
        }
        $keyMaps[$lg] = $map
    }
    $allKeys = [System.Collections.Generic.HashSet[string]]::new()
    foreach ($lg in $langs) { foreach ($k in $keyMaps[$lg].Keys) { [void]$allKeys.Add($k) } }
    if ($allKeys.Count -gt 0) {
        foreach ($lg in $langs) {
            $missing = @($allKeys | Where-Object { -not $keyMaps[$lg].ContainsKey($_) })
            if ($missing.Count -gt 0) {
                $sample = ($missing | Select-Object -First 5) -join ', '
                $msg = "L10N_MISSING: $lg missing $($missing.Count) Keyed keys ($sample)"
                if ($Strict) { Add-Fail $msg } else { Add-Warn $msg }
            }
        }
        # Placeholder token-set parity ({0}, {1}, ...) across all 3 languages
        foreach ($k in $allKeys) {
            $tokenSets = @{}
            foreach ($lg in $langs) {
                if ($keyMaps[$lg].ContainsKey($k)) {
                    $ph = @([regex]::Matches($keyMaps[$lg][$k], '\{\d+\}') | ForEach-Object { $_.Value } | Sort-Object -Unique)
                    $tokenSets[$lg] = ($ph -join ',')
                }
            }
            if ($tokenSets.Count -eq $langs.Count) {
                $distinct = @($tokenSets.Values | Select-Object -Unique)
                if ($distinct.Count -gt 1) {
                    $detail = ($langs | ForEach-Object { "$_=[$($tokenSets[$_])]" }) -join ', '
                    Add-Fail "L10N_PLACEHOLDER: Keyed '$k' placeholder mismatch ($detail)"
                }
            }
        }
        # Verify every literal "SM_...".Translate( key in Source\ exists in all 3 languages
        foreach ($f in $csFiles) {
            $raw = Get-Content $f.FullName -Raw -Encoding UTF8
            foreach ($m in [regex]::Matches($raw, '"(SM_[A-Za-z0-9_]+)"\.Translate\(')) {
                $tk = $m.Groups[1].Value
                foreach ($lg in $langs) {
                    if (-not $keyMaps[$lg].ContainsKey($tk)) {
                        Add-Fail ("L10N_UNDEF_KEY: '{0}' used in {1} missing in {2}" -f $tk, $f.Name, $lg)
                    }
                }
            }
        }
    }

    # DefInjected parity across zh-TW / zh-CN / en
    $defInjSets = @{}
    foreach ($lg in $langs) {
        $dDir = Join-Path $langRoot "$lg\DefInjected"
        $set = [System.Collections.Generic.HashSet[string]]::new()
        if (Test-Path $dDir) {
            foreach ($df in Get-ChildItem $dDir -Recurse -Filter *.xml -ErrorAction SilentlyContinue) {
                $defType = $df.Directory.Name
                try {
                    [xml]$dd = Get-Content $df.FullName -Raw -Encoding UTF8
                    if ($dd.LanguageData) {
                        foreach ($node in $dd.LanguageData.ChildNodes) {
                            if ($node.NodeType -eq [System.Xml.XmlNodeType]::Element) {
                                [void]$set.Add("$defType::$($node.Name)")
                            }
                        }
                    }
                } catch {}
            }
        }
        $defInjSets[$lg] = $set
    }
    $allDefInj = [System.Collections.Generic.HashSet[string]]::new()
    foreach ($lg in $langs) { $allDefInj.UnionWith($defInjSets[$lg]) }
    if ($allDefInj.Count -gt 0) {
        foreach ($lg in $langs) {
            $missing = @($allDefInj | Where-Object { -not $defInjSets[$lg].Contains($_) })
            if ($missing.Count -gt 0) {
                $sample = ($missing | Select-Object -First 5) -join ', '
                $msg = "L10N_DEFINJ_MISSING: $lg missing $($missing.Count) DefInjected entries ($sample)"
                if ($Strict) { Add-Fail $msg } else { Add-Warn $msg }
            }
        }
    }
}

# 4. Optional Player.log check
if ($CheckLog) {
    $gameDir = Join-Path $env:USERPROFILE 'AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios'
    $logPath = Join-Path $gameDir 'Logs\Player.log'
    if (-not (Test-Path -LiteralPath $logPath -PathType Leaf)) {
        $logPath = Join-Path $gameDir 'Player.log'
    }
    if (Test-Path -LiteralPath $logPath -PathType Leaf) {
        $allLogLines = @(Get-Content $logPath -Encoding UTF8)
        $loadedLine = $null
        $logErrs = [System.Collections.Generic.List[string]]::new()
        $currentIsError = $false
        $currentHeader = ''
        $currentHeaderLine = 0
        $currentRecorded = $false
        for ($i = 0; $i -lt $allLogLines.Count; $i++) {
            $ln = $allLogLines[$i]
            if ($ln -match '^\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2}\.\d+\s+(INFO|WARN|ERROR|FATAL)\b') {
                $lvl = $Matches[1]
                $currentIsError = ($lvl -eq 'ERROR' -or $lvl -eq 'FATAL')
                $currentHeader = $ln.Trim()
                $currentHeaderLine = $i + 1
                $currentRecorded = $false
                if ($ln -match '\[StorageMechanism\] loaded') {
                    $loadedLine = $currentHeader
                }
                if ($ln -like '*StorageMechanism*' -and ($currentIsError -or $ln -match 'Exception|Failed')) {
                    $logErrs.Add(("L{0}: {1}" -f $currentHeaderLine, $currentHeader))
                    $currentRecorded = $true
                }
            } elseif ($currentIsError -and -not $currentRecorded -and $ln -like '*StorageMechanism*') {
                $logErrs.Add(("L{0} (stack L{1}): {2}" -f $currentHeaderLine, ($i + 1), $currentHeader))
                $currentRecorded = $true
            }
        }
        if ($loadedLine) {
            Write-Host ("LOG_LOAD: " + $loadedLine)
        } else {
            Add-Warn "LOG_LOAD: No '[StorageMechanism] loaded' line found in Player.log (game not restarted yet?)"
        }
        foreach ($e in ($logErrs | Select-Object -First 8)) {
            Add-Fail ("LOG_ERR: $e")
        }
    } else {
        Add-Warn "LOG_MISSING: Player.log not found"
    }
}

# 4.5. Headless Harmony verification via _dev\tools\VerifySM.exe (fail-closed + staleness check)
$verifyExe = Join-Path $root '_dev\tools\VerifySM.exe'
$dllPath   = Join-Path $root 'Assemblies\StorageMechanism.dll'
if (-not (Test-Path $verifyExe)) {
    $msg = "HARMONY_VERIFY: _dev\tools\VerifySM.exe missing"
    if ($Strict) { Add-Fail $msg } else { Add-Warn $msg }
} elseif (-not (Test-Path $dllPath)) {
    Add-Fail "HARMONY_VERIFY: Assemblies\StorageMechanism.dll missing (run build.ps1 first)"
} else {
    $dllTime = (Get-Item $dllPath).LastWriteTimeUtc
    $newestCs = $csFiles | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    if ($newestCs -and $newestCs.LastWriteTimeUtc -gt $dllTime.AddSeconds(1)) {
        Add-Fail ("HARMONY_VERIFY: Assemblies\StorageMechanism.dll is older than {0} (rebuild before check)" -f $newestCs.Name)
    } else {
        $ErrorActionPreference = 'Continue'
        $vOut = & dotnet $verifyExe $dllPath 2>&1 | ForEach-Object { "$_" }
        $vCode = $LASTEXITCODE
        $ErrorActionPreference = 'Stop'
        $pLine = ($vOut | Where-Object { $_ -match '^HARMONY_PATCHES=' } | Select-Object -First 1)
        if ($vCode -ne 0) {
            Add-Fail ("HARMONY_VERIFY: VerifySM exited $vCode ($pLine)")
        } elseif (-not $pLine) {
            Add-Fail "HARMONY_VERIFY: VerifySM exited 0 but printed no HARMONY_PATCHES= line"
        } else {
            Write-Host $pLine
        }
    }
}

# 5. Summary
Write-Host ("CHECK SUMMARY: {0} .cs, {1} .xml, {2} defs | {3} FAIL, {4} WARN" -f $csFiles.Count, $xmlFiles.Count, $seenDefs.Count, $fails.Count, $warns.Count)
foreach ($f in $fails) { Write-Host "  [FAIL] $f" }
foreach ($w in $warns) { Write-Host "  [WARN] $w" }

if ($fails.Count -gt 0) { exit 1 }
exit 0
