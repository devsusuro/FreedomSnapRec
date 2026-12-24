param(
    [string]$RuntimePath=(Join-Path $PSScriptRoot '..\FreedomSnapRec'),
    [string]$OutputPath=(Join-Path $PSScriptRoot '..\FreedomSnapRecPublication\FreedomSnapRec-NoFFmpeg.zip'),
    [switch]$SelfContained
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression
$runtimeRoot=[IO.Path]::GetFullPath($RuntimePath).TrimEnd([IO.Path]::DirectorySeparatorChar)
$zipPath=[IO.Path]::GetFullPath($OutputPath)
if($zipPath.StartsWith($runtimeRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Choose a ZIP outside the runtime directory.'}
$native=@('FreedomSnapRec.Imaging.dll','FreedomSnapRec.Capture.dll','D3D12CaptureHook.dll','D3D12CaptureHook.x86.dll','LegacyCaptureHook.x64.dll','LegacyCaptureHook.x86.dll','GameHookHost.x64.exe','GameHookHost.x86.exe')
$documents=@('LICENSE.txt','LICENSE.en.txt','THIRD-PARTY-NOTICES.md','PUBLICATION.md','README.md','ReadMe(KR).MD','ReadMe(EN).md','FFmpeg-SETUP.txt')
$managed=@('FreedomSnapRec.dll','FreedomSnapRec.deps.json','FreedomSnapRec.runtimeconfig.json','NAudio.Core.dll','NAudio.Wasapi.dll','ScreenRecorderLib.dll')
$required=@('FreedomSnapRec.exe','Icon/FreedomSnapRec.ico','Languages/ko-KR/about.txt','Languages/en-US/about.txt','licenses/Jpegli-BSD.txt','licenses/libjpeg-turbo-LICENSE.txt','licenses/libjpeg-turbo-README.ijg.txt','licenses/Highway-LICENSE.txt','licenses/skcms-BSD.txt','licenses/NAudio-MIT.txt','licenses/ScreenRecorderLib-MIT.txt','licenses/Microsoft-Detours-MIT.txt','licenses/NVIDIA-NVENC-header-MIT.txt','licenses/CC-BY-4.0.txt','licenses/dotnet-host-10.0.16/LICENSE.txt','licenses/dotnet-host-10.0.16/THIRD-PARTY-NOTICES.txt','sound/셔터음 출처(Source of the shutter sound).txt')+$native+$documents
if(!$SelfContained){$required+=$managed}else{$required+=@('ScreenRecorderLib.dll')}
foreach($n in 1..7){$required+="sound/shutter$n.wav"}
foreach($relative in $required){if(!(Test-Path -LiteralPath (Join-Path $runtimeRoot $relative) -PathType Leaf)){throw "Required release file missing: $relative"}}
if(!(Get-ChildItem -LiteralPath (Join-Path $runtimeRoot 'Themes') -Filter '*.ini' -File)){throw 'No theme files found.'}
if($SelfContained){foreach($name in @('NETCore-LICENSE.txt','NETCore-THIRD-PARTY-NOTICES.txt','WindowsDesktop-LICENSE.txt')){if(!(Get-ChildItem -LiteralPath (Join-Path $runtimeRoot 'licenses') -File -Recurse -Filter $name)){throw "Self-contained runtime notice missing: $name"}}}
$roots=@('FreedomSnapRec.exe','Icon/FreedomSnapRec.ico','FreedomSnapRec2(Multi run example).bat')+$native+$managed+$documents
$entries=@(foreach($file in Get-ChildItem -LiteralPath $runtimeRoot -File -Recurse){
    $relative=$file.FullName.Substring($runtimeRoot.Length+1).Replace('\','/')
    if($relative -match '(^|/)(tools|Cache|cache|Recordings|logs|obj|bin|\.git)(/|$)' -or $file.Extension -in @('.pdb','.log','.partial','.tmp') -or $relative -eq 'licenses/FFmpeg-build-info.json'){continue}
    $include=$relative -in $roots
    if($SelfContained -and !$relative.Contains('/') -and $file.Extension -eq '.dll' -and $file.Name -notmatch '^(avcodec|avdevice|avfilter|avformat|avutil|swresample|swscale)-\d+\.dll$'){$include=$true}
    if($SelfContained -and ($relative.StartsWith('.net/') -or $relative.StartsWith('dll/') -or $relative -match '^[a-z]{2}(?:-[A-Za-z]{2,4})?/[^/]+\.resources\.dll$')){$include=$true}
    $include=$include -or ($relative.StartsWith('Languages/') -and $file.Extension.ToLowerInvariant() -in @('.md','.txt','.xml','.png','.jpg','.jpeg','.gif','.svg','.webp'))
    $include=$include -or ($relative.StartsWith('Themes/') -and $file.Extension -eq '.ini')
    $include=$include -or ($relative.StartsWith('licenses/') -and $file.Extension.ToLowerInvariant() -in @('.txt','.md'))
    $include=$include -or $relative -match '^sound/shutter[1-7]\.wav$' -or $relative -eq 'sound/셔터음 출처(Source of the shutter sound).txt'
    if($include){[pscustomobject]@{File=$file.FullName;Relative=$relative}}
})
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($zipPath)) | Out-Null
$temporary=$zipPath+'.'+[Guid]::NewGuid().ToString('N')+'.partial'
try{
    $stream=[IO.File]::Open($temporary,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
    $zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$false)
    try{foreach($item in $entries){$entry=$zip.CreateEntry('FreedomSnapRec/'+$item.Relative,[IO.Compression.CompressionLevel]::Optimal);$output=$entry.Open();try{$inputFile=[IO.File]::OpenRead($item.File);try{$inputFile.CopyTo($output)}finally{$inputFile.Dispose()}}finally{$output.Dispose()}}}finally{$zip.Dispose();$stream.Dispose()}
    Move-Item -LiteralPath $temporary -Destination $zipPath -Force
}finally{if(Test-Path -LiteralPath $temporary){Remove-Item -LiteralPath $temporary}}
Get-FileHash -LiteralPath $zipPath -Algorithm SHA256
