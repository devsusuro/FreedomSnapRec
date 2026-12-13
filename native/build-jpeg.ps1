param([string]$BuildPath,[string]$OutputPath=(Join-Path $PSScriptRoot 'FreedomSnapRec.Imaging.dll'))
$ErrorActionPreference='Stop'
if(!$BuildPath){$BuildPath=Join-Path $(if(Test-Path 'X:/'){'X:/temp'}else{[IO.Path]::GetTempPath()}) 'FreedomSnapRec-Jpeg-build'}
$BuildPath=[IO.Path]::GetFullPath($BuildPath);[IO.Directory]::CreateDirectory($BuildPath)|Out-Null
$vs='C:/Program Files/Microsoft Visual Studio/2022/Community'
$cm=Join-Path $vs 'Common7/IDE/CommonExtensions/Microsoft/CMake/CMake/bin/cmake.exe'
if(!(Test-Path -LiteralPath $cm)){$cm=(Get-Command cmake -ErrorAction Stop).Source}
$vendor=Join-Path $PSScriptRoot 'vendor';$turbo=Join-Path $BuildPath 'turbo-build';$jpegli=Join-Path $BuildPath 'jpegli-build'
& $cm -S "$vendor/libjpeg-turbo" -B $turbo -G 'Visual Studio 17 2022' -A x64 -DENABLE_SHARED=OFF -DENABLE_STATIC=ON -DWITH_TOOLS=OFF -DWITH_TESTS=OFF -DWITH_TURBOJPEG=OFF -DWITH_SIMD=OFF -DWITH_CRT_DLL=OFF
if($LASTEXITCODE){throw 'libjpeg-turbo configure failed'}
& $cm --build $turbo --config Release --target jpeg-static --parallel 4
if($LASTEXITCODE){throw 'libjpeg-turbo build failed'}
& $cm -S "$vendor/jpegli" -B $jpegli -G 'Visual Studio 17 2022' -A x64 -DBUILD_SHARED_LIBS=OFF -DBUILD_TESTING=OFF -DJPEGLI_ENABLE_TOOLS=OFF -DJPEGLI_ENABLE_SJPEG=OFF -DJPEGLI_ENABLE_SKCMS=ON -DJPEGLI_ENABLE_JNI=OFF -DJPEGLI_ENABLE_DOXYGEN=OFF -DJPEGLI_ENABLE_MANPAGES=OFF -DJPEGLI_ENABLE_BENCHMARK=OFF -DJPEGLI_ENABLE_FUZZERS=OFF -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded
if($LASTEXITCODE){throw 'Jpegli configure failed'}
& $cm --build $jpegli --config Release --target jpegli-static --parallel 4
if($LASTEXITCODE){throw 'Jpegli build failed'}
$vc=(Get-ChildItem "$vs/VC/Tools/MSVC" -Directory|Sort-Object Name -Descending|Select-Object -First 1).FullName
$sdk='C:/Program Files (x86)/Windows Kits/10';$version='10.0.22621.0';$oldInclude=$env:INCLUDE;$oldLib=$env:LIB
try{
 $env:INCLUDE="$vc/include;$sdk/Include/$version/ucrt;$sdk/Include/$version/shared;$sdk/Include/$version/um"
 $env:LIB="$vc/lib/x64;$sdk/Lib/$version/ucrt/x64;$sdk/Lib/$version/um/x64"
 & "$vc/bin/Hostx64/x64/cl.exe" /nologo /std:c++17 /EHsc /O2 /MT /LD "/I$vendor/jpegli" "/I$jpegli/lib/include/jpegli" (Join-Path $PSScriptRoot 'JpegSave.cpp') "/Fo:$BuildPath/JpegSave.obj" /link "/OUT:$OutputPath" "/IMPLIB:$BuildPath/Imaging.lib" "$jpegli/lib/Release/jpegli-static.lib" "$jpegli/third_party/highway/Release/hwy.lib" "$turbo/Release/jpeg-static.lib"
 if($LASTEXITCODE){throw 'JPEG wrapper build failed'}
}finally{$env:INCLUDE=$oldInclude;$env:LIB=$oldLib}
