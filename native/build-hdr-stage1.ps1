param([Parameter(Mandatory=$true)][string]$OutputDirectory)
$ErrorActionPreference='Stop';$oldInclude=$env:INCLUDE;$oldLib=$env:LIB
try {
    $vc=(Get-ChildItem -LiteralPath 'C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Tools\MSVC' -Directory | Sort-Object Name -Descending | Select-Object -First 1).FullName
    $sdk='C:\Program Files (x86)\Windows Kits\10';$version='10.0.22621.0'
    $env:INCLUDE="$vc\include;$sdk\Include\$version\ucrt;$sdk\Include\$version\shared;$sdk\Include\$version\um;$sdk\Include\$version\winrt"
    $out=[IO.Path]::GetFullPath($OutputDirectory);New-Item -ItemType Directory -Path $out -Force | Out-Null
    foreach($arch in @('x64','x86')) {
        $obj=Join-Path $env:TEMP "SnapRec_Work\DxHdrStage1\native-obj\$arch";New-Item -ItemType Directory -Path $obj -Force | Out-Null
        $env:LIB="$vc\lib\$arch;$sdk\Lib\$version\ucrt\$arch;$sdk\Lib\$version\um\$arch"
        & "$vc\bin\Hostx64\$arch\cl.exe" /nologo /std:c++17 /EHsc /W4 /O2 /MT (Join-Path $PSScriptRoot 'GameHdrStage1Sample.cpp') "/Fo:$obj\GameHdrStage1Sample.obj" /link "/OUT:$out\GameHdrStage1Sample.$arch.exe" d3d11.lib d3d12.lib dxgi.lib user32.lib
        if($LASTEXITCODE){throw "HDR fixture build failed: $arch"}
    }
} finally {$env:INCLUDE=$oldInclude;$env:LIB=$oldLib}
