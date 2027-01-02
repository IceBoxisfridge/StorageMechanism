# Compile the local tests against this build. Never trust an old scratch executable.
param([switch]$VerifierOnly)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Push-Location -LiteralPath $root
try {
    $csc = Join-Path (Split-Path $root -Parent) 'toolchain\roslyn\pkg\tasks\netcore\bincore\csc.dll'
    $scratch = Join-Path $root '_dev\scratch'
    [IO.Directory]::CreateDirectory($scratch) | Out-Null
    $runtime = (Get-Content Source\refs.rsp | Where-Object {$_ -like '*System.Private.CoreLib.dll*'} | Select-Object -First 1) -replace '^/r:"','' -replace '"$',''
    $rt=Split-Path $runtime -Parent
    $extra = @('System.Reflection.Emit.ILGeneration','System.Runtime.Loader','System.Reflection.Emit','System.Reflection.Emit.Lightweight') | ForEach-Object { "-r:$rt\$_.dll" }
    if ($VerifierOnly) {
        & dotnet $csc -nologo -warnaserror+ -optimize+ -target:exe "-out:$PSScriptRoot\VerifySM.exe" "@Source\refs.rsp" @extra "$PSScriptRoot\VerifySM.cs"
        if ($LASTEXITCODE -ne 0) { throw 'Compile failed VerifySM' }
        return
    }
    Copy-Item -LiteralPath Assemblies\StorageMechanism.dll -Destination "$scratch\StorageMechanism.dll" -Force
    foreach($name in @('TestD0Ledger','TestS33BlackMarket','TestS34MilestonesAndEject','TestS35ApiAndEndpoint','TestSM105','TestSMCompat105','TestSM110','TestSM150','TestSM151','TestSM160','TestSM170','TestSM180','TestSM190','TestSM211','TestSM212Ground','TestSM212Trade','TestSM212Cart','TestSM212Chip','TestSM213Menu','TestSM214Compat','TestSM215Perf')){
        $exe = Join-Path $scratch ($name+'.exe')
        Copy-Item -LiteralPath "$PSScriptRoot\TestD0Ledger.runtimeconfig.json" -Destination "$scratch\$name.runtimeconfig.json" -Force
        $inputs = @("$PSScriptRoot\$name.cs")
        if ($name -eq 'TestD0Ledger') { $inputs += "$PSScriptRoot\TestD0Ledger.Fixtures.cs" }
        & dotnet $csc -nologo -warnaserror+ -optimize+ -target:exe "-out:$exe" "@Source\refs.rsp" @extra "-r:Assemblies\StorageMechanism.dll" @inputs
        if ($LASTEXITCODE -ne 0) { throw "Compile failed $name" }
        # S34 runs in TestSM105 with the MechBay DLC toggle simulated.
        if ($name -eq 'TestS34MilestonesAndEject') { continue }
        & dotnet $exe
        if ($LASTEXITCODE -ne 0) {throw "Failed $name"}
    }
} finally { Pop-Location }
