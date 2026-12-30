# Loaded by SM.ps1. A local delta contains only changed project files. Never mirror a folder.
function Get-SMFiles([string]$directory){
    foreach($sub in 'About','Assemblies','Defs','Languages','Patches','Presets','Textures','Optional','Source','_dev','StorageMechanism_ExampleAddon','.agents','docs'){
        $item=Join-Path $directory $sub
        if(!(Test-Path -LiteralPath $item)){continue}
        Get-ChildItem -LiteralPath $item -File -Recurse -Force | ForEach-Object {
            $rel=$_.FullName.Substring($directory.Length+1)
            if($rel -notmatch '^_dev\\scratch\\|\.exe$|\.(tmp|log|bak|pdb)$' -and $rel -notmatch '^Assemblies\\(?!StorageMechanism\.dll$)'){
                $rel
            }
        }
    }
    Get-ChildItem -LiteralPath $directory -File -Force | Where-Object {$_.Name -match '\.(ps1|md|cmd|txt)$|^LoadFolders\.xml$|^LICENSE$|^\.gitignore$'} | ForEach-Object {$_.Name}
}
function Copy-SMFile([string]$source,[string]$target){
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
    [IO.File]::Copy($source,$target,$false)
}
function New-SMStage {
    Test-SMMetadata
    if(!$WorkDir -or ![IO.Path]::IsPathRooted($WorkDir)){throw '請使用新的工作區絕對路徑 -WorkDir'}
    $out=[IO.Path]::GetFullPath($WorkDir).TrimEnd('\')
    if((Test-Path -LiteralPath $out) -or $out.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)){throw '使用尚不存在且在專案外的目錄'}
    $copy=Join-Path $out 'StorageMechanism'
    $list=@(foreach($rel in Get-SMFiles $root){
        Copy-SMFile "$root\$rel" "$copy\$rel"
        [pscustomobject]@{Path=$rel;Before=(Get-SMDigest "$copy\$rel")}
    })
    Get-ChildItem -LiteralPath "$base\$compiler" -File | ForEach-Object {
        Copy-SMFile $_.FullName "$out\$compiler\$($_.Name)"
    }
    foreach($name in 'AGENTS.md','SM.cmd'){
        if(Test-Path -LiteralPath "$base\$name"){Copy-SMFile "$base\$name" "$out\$name"}
    }
    [pscustomobject]@{Version=$version; Files=$list} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$out\baseline.json" -Encoding UTF8
    "副本 v$version  $($list.Count) 個檔案  $copy"
}
function New-SMPackage {
    if(!(Test-Path -LiteralPath "$base\baseline.json")){throw '只在 Stage 建立的工作副本中執行 Package'}
    $baseline=Get-Content -LiteralPath "$base\baseline.json" -Raw -Encoding UTF8|ConvertFrom-Json
    if([version]$version -le [version]$baseline.Version){throw '請先更新版本與重點'}
    $name="StorageMechanism-$version"
    $zip="$base\$name.zip"
    if(Test-Path -LiteralPath $zip){throw "已存在 $zip，請先保留並移開"}
    Invoke-SMCheck
    $out="$base\build-$([guid]::NewGuid().ToString('N'))\$name"
    $prior=@{}
    foreach($file in $baseline.Files){
        $prior[$file.Path]=$file.Before
        if(!(Test-Path -LiteralPath (Join-Path $root $file.Path) -PathType Leaf)){throw "發現移除檔案，請先處理相容性並保留原檔 $($file.Path)"}
    }
    $manifest=@(foreach($rel in Get-SMFiles $root){
        $hash=Get-SMDigest "$root\$rel"
        $old=if($prior.ContainsKey($rel)){$prior[$rel]}else{'ABSENT'}
        if($old -eq $hash){continue}
        $runtime=$rel -match '^(About|Assemblies|Defs|Languages|Textures|Patches|Presets|Optional)\\|^LoadFolders\.xml$'
        Copy-SMFile "$root\$rel" "$out\Payload\$rel"
        [pscustomobject]@{Path=$rel;Game=$runtime;Root=$false;Before=$old;From105='N/A';From110='N/A';From150='N/A';After=$hash}
    })
    if($manifest.Path -notcontains 'About\About.xml' -or $manifest.Path -notcontains 'CHANGELOG.md'){throw '缺少版本或變更紀錄'}
    $manifest|ConvertTo-Json -Depth 4|Set-Content "$out\files.json" -Encoding UTF8
    Copy-SMFile "$root\_dev\tools\SyncCheck.ps1" "$out\SyncCheck.ps1"
    $script=[IO.File]::ReadAllText("$root\_dev\tools\Update.ps1.in").Replace('@@HASH@@',(Get-SMDigest "$out\files.json")).Replace('@@VERSION@@',$version).Replace('@@SYNC@@',(Get-SMDigest "$out\SyncCheck.ps1"))
    [IO.File]::WriteAllText("$out\Update.ps1",$script,[Text.UTF8Encoding]::new($true))
    foreach($cmd in 'Install.cmd','Restore.cmd'){ Copy-SMFile "$root\_dev\tools\$cmd.in" "$out\$cmd" }
    @($history[0],"由本機 $($baseline.Version) 升級。保留升級前存檔，關閉遊戲，解壓到 Mods 外執行 Install.cmd。",
        "Restore.cmd 僅復原本次檔案，回復後載入更新前存檔。備份在桌面 StorageMechanism_Mod\Backups\SM-before-$version。",
        '若提示內容衝突，回到最新桌面專案重新 Stage 並合併變動。詳見 Payload\CHANGELOG.md。')|Set-Content "$out\README.txt" -Encoding UTF8
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$out\Update.ps1" -CheckOnly
    if($LASTEXITCODE -ne 0){throw "原始檔案比對失敗，保留工作副本 $root"}
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($out,$zip,[IO.Compression.CompressionLevel]::Optimal,$true)
    "已建立 $zip  $($manifest.Count) 項變更，尚未安裝"
}
