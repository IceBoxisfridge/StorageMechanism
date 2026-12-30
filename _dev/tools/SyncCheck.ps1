# Read-only runtime parity check. Streaming SHA-256 also catches equal-length edits.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Project,
    [Parameter(Mandatory=$true)][string]$Game,
    [switch]$Strict
)
$ErrorActionPreference='Stop'
$folders='About','Assemblies','Defs','Languages','Textures','Presets','Patches','Optional'
function Get-SMRuntimeIndex([string]$basePath) {
    $basePath=(Get-Item -LiteralPath $basePath -Force).FullName.TrimEnd('\')
    $index=@{}
    foreach($folder in $folders){
        $path=Join-Path $basePath $folder
        if(!(Test-Path -LiteralPath $path)){continue}
        if(!(Test-Path -LiteralPath $path -PathType Container)){throw "預期為資料夾 $path"}
        foreach($file in Get-ChildItem -LiteralPath $path -File -Recurse -Force){
            $index[$file.FullName.Substring($basePath.Length+1)]=$file.FullName
        }
    }
    $loadFolders=Join-Path $basePath 'LoadFolders.xml'
    if(Test-Path -LiteralPath $loadFolders){
        if(!(Test-Path -LiteralPath $loadFolders -PathType Leaf)){throw "預期為檔案 $loadFolders"}
        $index['LoadFolders.xml']=$loadFolders
    }
    return $index
}
function Get-SMRuntimeHash([string]$path){
    $stream=[IO.File]::OpenRead($path)
    try {return [BitConverter]::ToString($sha.ComputeHash($stream))}
    finally {$stream.Dispose()}
}
$source=Get-SMRuntimeIndex $Project
$active=Get-SMRuntimeIndex $Game
$required='About\About.xml','Assemblies\StorageMechanism.dll'
$names=@($source.Keys)+@($active.Keys)+$required | Sort-Object -Unique
$matched=0
$sha=[Security.Cryptography.SHA256]::Create()
try {
    $diff=@(foreach($name in $names){
        if(!$source.ContainsKey($name) -and !$active.ContainsKey($name)){"兩端缺少必要檔案 $name"}
        elseif(!$source.ContainsKey($name)){"僅遊戲有 $name"}
        elseif(!$active.ContainsKey($name)){"僅專案有 $name"}
        elseif((Get-SMRuntimeHash $source[$name]) -ne (Get-SMRuntimeHash $active[$name])){"內容不同 $name"}
        else {$matched++}
    })
} finally {$sha.Dispose()}
if(!$diff.Count){
    "同步檢查通過，專案與遊戲的 $matched 個遊戲用檔案 SHA-256 全部一致。"
} else {
    $summary="尚未同步。$matched 個檔案一致，$($diff.Count) 項差異。"
    $summary
    $diff | Select-Object -First 10
    if($diff.Count -gt 10){
        '其餘差異請用 -Verbose 查看。'
        $diff | Select-Object -Skip 10 | ForEach-Object {Write-Verbose $_}
    }
    if($Strict){throw $summary}
}