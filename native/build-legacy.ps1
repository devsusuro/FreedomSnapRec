param([string]$OutputDirectory=$PSScriptRoot,[switch]$Samples)
$ErrorActionPreference='Stop'
$taskOldInclude=$env:INCLUDE
$taskOldLib=$env:LIB
try {
$taskVc=(Get-ChildItem 'C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Tools\MSVC' -Directory | Sort-Object Name -Descending | Select-Object -First 1).FullName
$taskSdk='C:\Program Files (x86)\Windows Kits\10'
$taskVersion='10.0.22621.0'
$env:INCLUDE="$taskVc\include;$taskSdk\Include\$taskVersion\ucrt;$taskSdk\Include\$taskVersion\shared;$taskSdk\Include\$taskVersion\um;$taskSdk\Include\$taskVersion\winrt"
$taskOut=[IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $taskOut -Force | Out-Null
foreach($taskArch in @('x64','x86')) {
    $env:LIB="$taskVc\lib\$taskArch;$taskSdk\Lib\$taskVersion\ucrt\$taskArch;$taskSdk\Lib\$taskVersion\um\$taskArch"
    $taskCl="$taskVc\bin\Hostx64\$taskArch\cl.exe"
    $taskObj=Join-Path (Join-Path $taskOut 'obj') $taskArch
    New-Item -ItemType Directory $taskObj -Force | Out-Null
    $taskFiles=@('LegacyCapture.cpp','LegacyGdiSource.cpp','LegacyPublicationTrace.cpp','LegacyDxgi.cpp','LegacyFpsOverlay.cpp','LegacyFpsOverlay10.cpp','LegacyFpsOverlay9.cpp','LegacyFpsOverlay8.cpp','LegacyFpsOverlayDraw.cpp','LegacyHdrDx11.cpp','LegacyD3D9.cpp','LegacyD3D8.cpp','LegacyDirectDraw.cpp') | ForEach-Object {Join-Path $PSScriptRoot $_}
    $taskFiles+=@('detours.cpp','modules.cpp','disasm.cpp','image.cpp','creatwth.cpp','disolx86.cpp','disolx64.cpp','disolia64.cpp','disolarm.cpp','disolarm64.cpp') | ForEach-Object {Join-Path (Join-Path $PSScriptRoot 'detours') $_}
    & $taskCl /nologo /std:c++17 /W4 /EHsc /O2 /MT /LD $taskFiles "/Fo:$taskObj\" /link "/OUT:$taskOut\LegacyCaptureHook.$taskArch.dll" "/IMPLIB:$taskObj\LegacyHook.lib" "/DEF:$PSScriptRoot\LegacyHook.def" d3d11.lib d3d10.lib d3d10_1.lib d3d9.lib dxgi.lib dxguid.lib d3dcompiler.lib user32.lib comctl32.lib gdi32.lib
    if($LASTEXITCODE -ne 0){throw "Legacy $taskArch hook build failed"}
    & $taskCl /nologo /std:c++17 /W4 /EHsc /O2 /MT (Join-Path $PSScriptRoot 'GameHookHost.cpp') "/Fo:$taskObj\GameHookHost.obj" /link "/OUT:$taskOut\GameHookHost.$taskArch.exe" user32.lib ddraw.lib dxguid.lib d3d11.lib d3d10_1.lib dxgi.lib
    if($LASTEXITCODE -ne 0){throw "Legacy $taskArch host build failed"}
    if($Samples){
        & $taskCl /nologo /std:c++17 /W4 /EHsc /O2 /MT (Join-Path $PSScriptRoot 'LegacyOverlaySample.cpp') "/Fo:$taskObj\LegacyOverlaySample.obj" /link /SUBSYSTEM:WINDOWS "/OUT:$taskOut\LegacyOverlaySample.$taskArch.exe" d3d11.lib d3d10_1.lib d3d10.lib d3d9.lib dxgi.lib user32.lib
        if($LASTEXITCODE -ne 0){throw "Legacy overlay $taskArch sample build failed"}
        & $taskCl /nologo /std:c++17 /W4 /EHsc /O2 /MT (Join-Path $PSScriptRoot 'DxgiOverlaySample.cpp') "/Fo:$taskObj\DxgiOverlaySample.obj" /link /SUBSYSTEM:WINDOWS "/OUT:$taskOut\DxgiOverlaySample.$taskArch.exe" d3d11.lib d3d10_1.lib d3d10.lib d3d9.lib dxgi.lib user32.lib
        if($LASTEXITCODE -ne 0){throw "DXGI overlay $taskArch sample build failed"}
        & $taskCl /nologo /std:c++17 /W4 /EHsc /O2 /MT (Join-Path $PSScriptRoot 'LegacyCaptureSample.cpp') "/Fo:$taskObj\LegacyCaptureSample.obj" /link /SUBSYSTEM:WINDOWS "/OUT:$taskOut\LegacyCaptureSample.$taskArch.exe" d3d11.lib d3d10_1.lib d3d10.lib d3d9.lib dxgi.lib user32.lib
        if($LASTEXITCODE -ne 0){throw "Legacy $taskArch sample build failed"}
        & $taskCl /nologo /std:c++17 /W4 /EHsc /O2 /MT (Join-Path $PSScriptRoot 'DirectDrawCaptureSample.cpp') "/Fo:$taskObj\DirectDrawCaptureSample.obj" /link /SUBSYSTEM:WINDOWS "/OUT:$taskOut\DirectDrawCaptureSample.$taskArch.exe" ddraw.lib dxguid.lib user32.lib gdi32.lib
        if($LASTEXITCODE -ne 0){throw "DirectDraw $taskArch sample build failed"}
    }
}
} finally {
    $env:INCLUDE=$taskOldInclude
    $env:LIB=$taskOldLib
}
