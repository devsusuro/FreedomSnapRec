param([string]$D3D12SampleOutput,[string]$D3D12HookOutput,[ValidateSet("x64","x86")][string]$D3D12Architecture="x64")
$taskOldInclude=$env:INCLUDE;$taskOldLib=$env:LIB
try {

$ErrorActionPreference='Stop'
$buildAll=!$D3D12SampleOutput -and !$D3D12HookOutput
if($buildAll){$D3D12Architecture='x64';$D3D12HookOutput=Join-Path $PSScriptRoot 'D3D12CaptureHook.dll'}
$taskVs='C:\Program Files\Microsoft Visual Studio\2022\Community'
$taskVc=(Get-ChildItem -LiteralPath (Join-Path $taskVs 'VC\Tools\MSVC') -Directory | Sort-Object Name -Descending | Select-Object -First 1).FullName
$taskSdk='C:\Program Files (x86)\Windows Kits\10'
$taskVersion='10.0.22621.0'
$env:INCLUDE="$taskVc\include;$taskSdk\Include\$taskVersion\ucrt;$taskSdk\Include\$taskVersion\shared;$taskSdk\Include\$taskVersion\um;$taskSdk\Include\$taskVersion\winrt;$taskSdk\Include\$taskVersion\cppwinrt"
$env:LIB="$taskVc\lib\$D3D12Architecture;$taskSdk\Lib\$taskVersion\ucrt\$D3D12Architecture;$taskSdk\Lib\$taskVersion\um\$D3D12Architecture"
if($D3D12HookOutput){
    $hookDll=[IO.Path]::GetFullPath($D3D12HookOutput)
    $hookObj=[IO.Path]::ChangeExtension($hookDll,'.obj')
    $hookLib=[IO.Path]::ChangeExtension($hookDll,'.lib')
    $hookObjDir=Join-Path ([IO.Path]::GetDirectoryName($hookDll)) ("obj-dx12-"+$D3D12Architecture)
    New-Item -ItemType Directory -Path $hookObjDir -Force | Out-Null
    $hookFiles=@((Join-Path $PSScriptRoot 'D3D12CaptureHook.cpp'),(Join-Path $PSScriptRoot 'GameFpsD3D12.cpp'))
    $hookFiles+=@('detours.cpp','modules.cpp','disasm.cpp','image.cpp','creatwth.cpp','disolx86.cpp','disolx64.cpp','disolia64.cpp','disolarm.cpp','disolarm64.cpp') | ForEach-Object {Join-Path (Join-Path $PSScriptRoot 'detours') $_}
    & "$taskVc\bin\Hostx64\$D3D12Architecture\cl.exe" /nologo /std:c++17 /W4 /EHsc /O2 /MT /LD $hookFiles "/Fo:$hookObjDir\" /link "/OUT:$hookDll" "/IMPLIB:$hookLib" $(if($D3D12Architecture -eq "x86"){"/DEF:$PSScriptRoot\D3D12Hook.def"}) d3d12.lib dxgi.lib d3dcompiler.lib user32.lib comctl32.lib
    if($LASTEXITCODE -ne 0){throw 'D3D12 capture hook build failed'}
}
if($D3D12SampleOutput){
    $sampleExe=[IO.Path]::GetFullPath($D3D12SampleOutput)
    $sampleObj=[IO.Path]::ChangeExtension($sampleExe,'.obj')
    & "$taskVc\bin\Hostx64\$D3D12Architecture\cl.exe" /nologo /std:c++17 /W4 /EHsc /O2 /MT (Join-Path $PSScriptRoot 'D3D12CaptureSample.cpp') "/Fo:$sampleObj" /link /SUBSYSTEM:WINDOWS "/OUT:$sampleExe" d3d12.lib dxgi.lib user32.lib
    if($LASTEXITCODE -ne 0){throw 'D3D12 sample build failed'}
    return
}
if(!$buildAll){return}
& $PSCommandPath -D3D12HookOutput (Join-Path $PSScriptRoot "D3D12CaptureHook.x86.dll") -D3D12Architecture x86
& (Join-Path $PSScriptRoot 'build-legacy.ps1')
$env:LIB="$taskVc\lib\x64;$taskSdk\Lib\$taskVersion\ucrt\x64;$taskSdk\Lib\$taskVersion\um\x64"
& "$taskVc\bin\Hostx64\x64\cl.exe" /nologo /std:c++17 /EHsc /O2 /MT /LD (Join-Path $PSScriptRoot 'FreedomSnapRec.Capture.cpp') "/Fo:$PSScriptRoot\FreedomSnapRec.Capture.obj" /link "/OUT:$PSScriptRoot\FreedomSnapRec.Capture.dll" "/IMPLIB:$PSScriptRoot\FreedomSnapRec.Capture.lib" d3dcompiler.lib d3d11.lib dxgi.lib windowsapp.lib gdi32.lib user32.lib windowscodecs.lib ole32.lib oleaut32.lib dwmapi.lib
if($LASTEXITCODE -ne 0){throw 'Native capture build failed'}
& (Join-Path $PSScriptRoot 'build-jpeg.ps1')
} finally {$env:INCLUDE=$taskOldInclude;$env:LIB=$taskOldLib}
