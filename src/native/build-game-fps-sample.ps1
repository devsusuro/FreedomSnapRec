param([Parameter(Mandatory=$true)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$oldInclude=$env:INCLUDE;$oldLib=$env:LIB
try{
    $vc=(Get-ChildItem 'C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Tools\MSVC' -Directory|Sort-Object Name -Descending|Select-Object -First 1).FullName
    $sdk='C:\Program Files (x86)\Windows Kits\10';$version='10.0.22621.0';$out=[IO.Path]::GetFullPath($OutputDirectory)
    $env:INCLUDE="$vc\include;$sdk\Include\$version\ucrt;$sdk\Include\$version\shared;$sdk\Include\$version\um;$sdk\Include\$version\winrt"
    foreach($arch in @('x64','x86')){
        $env:LIB="$vc\lib\$arch;$sdk\Lib\$version\ucrt\$arch;$sdk\Lib\$version\um\$arch";$obj=Join-Path $out "obj-fps-$arch";New-Item -ItemType Directory $obj -Force|Out-Null
        & "$vc\bin\Hostx64\$arch\cl.exe" /nologo /std:c++17 /W4 /EHsc /O2 /MT (Join-Path $PSScriptRoot 'GameFpsSample.cpp') (Join-Path $PSScriptRoot 'LegacyFpsOverlay.cpp') (Join-Path $PSScriptRoot 'LegacyFpsOverlay10.cpp') "/Fo:$obj\" /link /SUBSYSTEM:WINDOWS "/OUT:$out\GameFpsSample.$arch.exe" d3d11.lib d3d10.lib dxgi.lib d3dcompiler.lib user32.lib
        if($LASTEXITCODE -ne 0){throw 'FPS sample build failed'}
    }
}finally{$env:INCLUDE=$oldInclude;$env:LIB=$oldLib}
