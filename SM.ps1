[CmdletBinding()]
param(
 [Parameter(Position=0)][ValidateSet('Status','Focus','Logs','Tools','History','Version','Verify','Stage','Package','SyncCheck')][string]$Action='Status',
 [Parameter(Position=1)][string]$Topic='', [string]$NewVersion, [string]$Summary, [string]$SummaryCN, [string]$SummaryEN, [string]$SummaryRU, [string]$WorkDir
)
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
$root=$PSScriptRoot
$base=Split-Path $root -Parent
$gameRoot='C:\Program Files (x86)\Steam\steamapps\common\RimWorld'
$game="$gameRoot\Mods\StorageMechanism"
$data="$env:USERPROFILE\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios"
$about="$root\About\About.xml"
$core="$root\Source\Core\StorageMechanismMod.cs"
$changes="$root\CHANGELOG.md"
$draft="$root\_dev\tools\workshop.vdf"
$compiler='toolchain\roslyn\pkg\tasks\netcore\bincore'
$localDesktop="$env:USERPROFILE\Desktop\StorageMechanism_Mod"
$version=([xml][IO.File]::ReadAllText($about)).ModMetaData.modVersion
$history=@(Select-String -LiteralPath $changes -Pattern '^## v' -Encoding UTF8 | ForEach-Object {$_.Line})
$noteFiles=@('ChineseTraditional','ChineseSimplified','English','Russian') | ForEach-Object {"$root\Languages\$_\Keyed\SM_Keys.xml"}
function Test-SMMetadata {
    foreach ($note in $noteFiles){
        $raw=[IO.File]::ReadAllText($note)
        if(!$raw.Contains("<!-- SM-release $version -->") -or $raw -notmatch '<SM_WhatsNewHighlights>[^<]*\S[^<]*</SM_WhatsNewHighlights>'){
            throw "更新視窗版本或內容缺漏 $note"
        }
    }
    $src=[IO.File]::ReadAllText($core)
    $xml=[IO.File]::ReadAllText($about)
    if ($version -notmatch '^\d+\.\d+\.\d+$' -or !$src.Contains('const string Version = "'+$version+'"') -or
        !$xml.Contains("（v$version）") -or !$xml.Contains("Mechanism (v$version)") -or
        ![IO.File]::ReadAllText($draft).Contains('"v'+$version+' ')) { throw '版本不同步，請檢查 About、C# 與 workshop.vdf 草稿。' }
    $last=$null
    foreach($line in $history){
        if($line -notmatch '^## v(\d+\.\d+\.\d+)\s+([^（(]+?)\s*[（(]\d{4}-\d{2}-\d{2}[）)]\s*$'){throw "缺版本重點或日期 $line"}
        $v=$Matches[1]
        if(($null -eq $last -and $v -ne $version) -or ($null -ne $last -and [version]$v -ge [version]$last)){throw "版本與 CHANGELOG.md 不符，重複或順序錯誤 $line"}
        $last=$v
    }
    if (!$last) {throw 'CHANGELOG.md 沒有版本紀錄'}
}
function Get-SMLogs {
    foreach($name in 'Player.log','Player-prev.log'){
        foreach($dir in "$data\Logs",$data){
            $f=Join-Path $dir $name
            if(Test-Path -LiteralPath $f -PathType Leaf){ $f;break }
        }
    }
}
function Get-SMDigest([string]$Path){
    if(Test-Path -LiteralPath $Path -PathType Leaf){
        $hash=[Security.Cryptography.SHA256]::Create()
        $stream=[IO.File]::OpenRead($Path)
        try {return [BitConverter]::ToString($hash.ComputeHash($stream)).Replace('-','')}
        finally {$stream.Dispose();$hash.Dispose()}
    }
    return 'ABSENT'
}
function Show-SMFocus {
    if(!$Topic -or !$Topic.Trim()){throw '範例 .\SM.cmd Focus -Topic 錢袋'}
    $hits=0
    $search=@($Topic)
    foreach($line in Get-Content "$root\_dev\Topics.txt" -Encoding UTF8){
        $words,$paths=$line.Split('|')
        $keys=$words.Split(' ')
        if(!($keys | Where-Object { $Topic.IndexOf($_,[StringComparison]::OrdinalIgnoreCase) -ge 0 -or $_ -eq $Topic })){continue}
        $hits++
        "$($keys[0])  Source/ 下的 $paths"
        $search+=$keys
        if($hits -ge 3){break}
    }
    if(!$hits){
        Get-ChildItem "$root\Source" -Recurse -Filter '*.cs' | Where-Object {$_.Name.IndexOf($Topic,[StringComparison]::OrdinalIgnoreCase) -ge 0} |
            Select-Object -First 6 | ForEach-Object {$_.FullName.Substring($root.Length+1)}
        '可查 _dev/Topics.txt，或以 Select-String -SimpleMatch 搜尋具體類別或訊息。'
    }
    Select-String -LiteralPath "$root\_dev\KNOWN_ISSUES_AND_FIXES.md" -Pattern $search -SimpleMatch -Encoding UTF8 |
      Select-Object -Last 3 | ForEach-Object { "舊例 L$($_.LineNumber) "+$_.Line.Substring(0,[Math]::Min(140,$_.Line.Length)) }
}
function Set-SMVersion {
    Test-SMMetadata
    if($NewVersion -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$' -or [version]$NewVersion -le [version]$version){throw "請指定高於 $version 的三段版本"}
    if(!$Summary -or !$Summary.Trim() -or $Summary.Length -gt 120 -or $Summary -match '[\x00-\x1f"\\()（）]'){throw '請提供單行重點，限制 120 字以內，避免引號、反斜線與括號'}
    $Summary=$Summary.Trim()
    $date=[TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([datetime]::UtcNow,'Taipei Standard Time').ToString('yyyy-MM-dd')
    $sources=@{};$next=@{};$hash=@{}
    $files=@($about,$core,$draft,$changes)+$noteFiles
    foreach($f in $files){ $hash[$f]=Get-SMDigest $f; $sources[$f]=[IO.File]::ReadAllText($f) }
    if([string]::IsNullOrWhiteSpace($SummaryCN)){
        Add-Type -AssemblyName Microsoft.VisualBasic
        $SummaryCN=[Microsoft.VisualBasic.Strings]::StrConv($Summary,[Microsoft.VisualBasic.VbStrConv]::SimplifiedChinese,2052)
    }
    if([string]::IsNullOrWhiteSpace($SummaryEN)){
        $SummaryEN=$Summary
        Write-Warning '未提供 -SummaryEN，英文頁暫用原文。交付前請補譯 SM_WhatsNewHighlights。'
    }
    if([string]::IsNullOrWhiteSpace($SummaryRU)){
        $SummaryRU=$SummaryEN
        Write-Warning '未提供 -SummaryRU，俄文頁暫用英文原文。交付前請補譯 SM_WhatsNewHighlights。'
    }
    $notes=@($Summary,$SummaryCN,$SummaryEN,$SummaryRU)
    for($i=0;$i -lt $noteFiles.Count;$i++){
        $file=$noteFiles[$i]
        $encoded=[Security.SecurityElement]::Escape($notes[$i].Trim())
        if($encoded -match '[\r\n{}]'){throw '重點請用單行文字並避免大括號'}
        $replacement='<SM_WhatsNewHighlights>'+$encoded+'</SM_WhatsNewHighlights>'
        $next[$file]=[regex]::Replace($sources[$file], '(?s)<SM_WhatsNewHighlights>.*?</SM_WhatsNewHighlights>',{param($m) $replacement}).Replace("<!-- SM-release $version -->","<!-- SM-release $NewVersion -->")
        $null=[xml]$next[$file]
    }
    $next[$about]=$sources[$about].Replace("<modVersion>$version</modVersion>","<modVersion>$NewVersion</modVersion>").Replace("（v$version）","（v$NewVersion）").Replace("Mechanism (v$version)","Mechanism (v$NewVersion)")
    $next[$core]=[regex]::Replace($sources[$core].Replace('const string Version = "'+$version+'"','const string Version = "'+$NewVersion+'"'),'const string ReleaseDate = "[^"]*"','const string ReleaseDate = "'+$date+'"')
    $next[$draft]=[regex]::Replace($sources[$draft],'("changenote"\s+")[^"]*"',{param($m) $m.Groups[1].Value+'v'+$NewVersion+' '+$Summary+'"'})
    $nl=[Environment]::NewLine
    $next[$changes]=$sources[$changes].Insert($sources[$changes].IndexOf($history[0]),"## v$NewVersion $Summary（$date）$nl$nl- $Summary$nl$nl")
    $written=@()
    $backup="$root\_dev\scratch\version-$([guid]::NewGuid().ToString('N'))"
    [IO.Directory]::CreateDirectory($backup)|Out-Null
    try {
        foreach($file in $files){
            if((Get-SMDigest $file) -ne $hash[$file] -or $sources[$file] -ceq $next[$file]){throw "已變動或找不到版本 $file"}
            $save=Join-Path $backup ($file.Substring($root.Length+1).Replace('\','_'))
            $tmp=$save+'.new'
            $origBytes=[IO.File]::ReadAllBytes($file)
            $bom=$origBytes.Length -ge 3 -and $origBytes[0] -eq 239 -and $origBytes[1] -eq 187 -and $origBytes[2] -eq 191
            [IO.File]::WriteAllText($tmp,$next[$file],[Text.UTF8Encoding]::new($bom))
            [IO.File]::Replace($tmp,$file,$save)
            $written+=$file
        }
        $version=$NewVersion
        $history=@(Select-String -LiteralPath $changes -Pattern '^## v' -Encoding UTF8 | ForEach-Object {$_.Line})
        Test-SMMetadata
    } catch {
        foreach($f in $written){
            if([IO.File]::ReadAllText($f) -ceq $next[$f]){[IO.File]::Copy((Join-Path $backup ($f.Substring($root.Length+1).Replace('\','_'))),$f,$true)}
        }
        throw
    }
    "已同步本地版本 $NewVersion。請補充 CHANGELOG.md，執行 Verify。備份 $backup"
}
function Invoke-SMCheck {
    Test-SMMetadata
    [IO.Directory]::CreateDirectory("$root\_dev\scratch")|Out-Null
    $log="$root\_dev\scratch\verify.log"
    "StorageMechanism v$version $(Get-Date -Format s)"|Set-Content $log -Encoding utf8
    foreach($step in 'build.ps1 -NoDeploy','_dev\tools\VerifySM105.ps1 -VerifierOnly','check.ps1 -Strict -CheckLog','_dev\tools\VerifySM105.ps1'){
        $argv=$step.Split(' ')
        $ErrorActionPreference='Continue'
        $output=@(& powershell.exe -NoProfile -ExecutionPolicy Bypass -File @argv 2>&1 |ForEach-Object {"$_"})
        $code=$LASTEXITCODE
        $ErrorActionPreference='Stop'
        Add-Content $log -Value (@($step)+$output) -Encoding UTF8
        if($code -or ($output -match '\b[1-9]\d* (warnings|WARN|FAIL)\b')){
            $output | Select-Object -Last 14 | ForEach-Object {$_.Substring(0,[Math]::Min(220,$_.Length))}
            throw "驗證未通過 $step，詳見 $log"
        }
        $output | Where-Object {$_ -match '^BUILD OK|^CHECK SUMMARY|^HARMONY_PATCHES='}
    }
    $result=[IO.File]::ReadAllText($log)
    foreach($marker in 'TEST_D0_PASS','TEST_S33_PASS','TEST_S34_PASS','S35_TESTS: \d+ passed, 0 failed','TEST_SM105_PASS','S36_TESTS: \d+ passed, 0 failed','TEST_SM110_PASS','TEST_SM150_PASS','TEST_SM151_PASS','TEST_SM160_PASS','TEST_SM170_PASS','TEST_SM180_PASS','TEST_SM190_PASS','TEST_SM211_PASS','TEST_SM212_GROUND_PASS','TEST_SM212_TRADE_PASS','TEST_SM212_CART_PASS','TEST_SM212_CHIP_PASS','TEST_SM213_MENU_PASS'){
        if($result -notmatch $marker){throw "缺少測試結果 $marker，詳見 $log"}
    }
    "PASS v$version 19 組無頭測試。詳細紀錄 $log"
}
Push-Location -LiteralPath $root
try {
    switch($Action){
        'Focus' {Show-SMFocus}
        'History' {$history}
        'SyncCheck' { & "$root\_dev\tools\SyncCheck.ps1" -Project $root -Game $game -Strict }
        'Tools' {
            foreach($exe in 'powershell.exe','dotnet','git','rg'){
                $cmd=Get-Command $exe -ErrorAction SilentlyContinue |Select-Object -First 1
                if($cmd){"$exe $($cmd.Source)"}else{"未安裝 $exe"}
            }
            foreach($f in "$base\$compiler\csc.dll","$localDesktop\toolchain\ilspycmd\pkg\tools\net10.0\any\ilspycmd.dll","$gameRoot\Assembly-CSharp.dll",
                "$gameRoot\..\..\workshop\content\294100\2009463077\1.7\Assemblies\0Harmony.dll","$root\Source\refs.rsp","$root\_dev\tools","$data\Logs"){
                $f=[IO.Path]::GetFullPath($f)
                if(Test-Path -LiteralPath $f){"OK $f"}else{"缺少 $f"}
            }
            '指令範例與部署限制見 _dev/TOOLS.md'
        }
        'Logs' {
            $logs=@(Get-SMLogs)
            if(!$logs){'無遊戲日誌'}
            foreach($f in $logs){
                "$f $((Get-Item $f).LastWriteTime.ToString('s'))"
                $n=0; $header='';$state=$false;$printed=0;$out=@()
                foreach($line in [IO.File]::ReadLines($f)){
                    $n++
                    if($line -match '^\d{4}-\d\d-\d\d .+?\s(INFO|WARN|ERROR|FATAL|DEBUG)\b'){
                        $state=$Matches[1] -in 'WARN','ERROR','FATAL';$header=$line;$start=$n
                    }
                    if($state -and $line -match 'StorageMechanism|\bSM_|儲能機關' -and $start -ne $printed){
                        $printed=$start
                        $out+="L$start "+$header.Substring(0,[Math]::Min(180,$header.Length))
                    }
                    if($line -match '\[StorageMechanism\] loaded v'){"L$n $line"}
                }
                if($out){$out | Select-Object -Last 5}else{'未找到本模組相關警告或錯誤'}
            }
        }
        'Version' {Set-SMVersion}
        'Verify' {Invoke-SMCheck}
        'Stage' { . "$root\_dev\tools\Bundle.ps1";New-SMStage }
        'Package' { . "$root\_dev\tools\Bundle.ps1";New-SMPackage }
        'Status' {
            try{Test-SMMetadata; $meta='一致'}catch{$meta=$_.Exception.Message}
            $deployed='未安裝'
            if(Test-Path "$game\About\About.xml"){$deployed=([xml][IO.File]::ReadAllText("$game\About\About.xml")).ModMetaData.modVersion}
            $dll=Get-SMDigest "$root\Assemblies\StorageMechanism.dll"
            $same=($dll -ne 'ABSENT' -and $dll -eq (Get-SMDigest "$game\Assemblies\StorageMechanism.dll"))
            "專案 $version  版本欄位 $meta  遊戲目錄 $deployed  DLL相同 $same"
            $history|Select-Object -First 1
            $log=Get-SMLogs|Select-Object -First 1
            $last=if($log){ Select-String -LiteralPath $log -Pattern '\[StorageMechanism\] loaded v' -Encoding UTF8 | Select-Object -Last 1 }
            if($last){"最後載入 $($last.Line)"}else{'找不到最近啟動版本'}
            if((Test-Path "$root\.git") -and (Get-Command git -ErrorAction SilentlyContinue)){
                $dirty=@(& git -C $root status --porcelain)
                if($LASTEXITCODE -eq 0){"Git $(& git -C $root rev-parse --short HEAD) 變動項目 $($dirty.Count)"}
            }elseif(Test-Path "$base\baseline.json"){'目前位於隔離副本'}else{'目前目錄無 Git 工作樹'}
            Get-Content "$root\_dev\NEXT.md" -Encoding UTF8 |Where-Object {$_ -match '^待'}|Select-Object -First 1
            'Focus -Topic 關鍵字 | Tools | Logs | History | Version | Verify | Stage | Package | SyncCheck'
        }
    }
} finally {Pop-Location}
