param([string]$OutputPath=(Join-Path $PSScriptRoot '..\FreedomSnapRecPublication\FreedomSnapRec-Source.zip'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression
$sourceRoot=[IO.Path]::GetFullPath($PSScriptRoot).TrimEnd([IO.Path]::DirectorySeparatorChar)
$zipPath=[IO.Path]::GetFullPath($OutputPath)
if($zipPath.StartsWith($sourceRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Choose an output ZIP outside the source directory.'}
$native=@('FreedomSnapRec.Imaging.dll','FreedomSnapRec.Capture.dll','D3D12CaptureHook.dll','D3D12CaptureHook.x86.dll','LegacyCaptureHook.x64.dll','LegacyCaptureHook.x86.dll','GameHookHost.x64.exe','GameHookHost.x86.exe')
$documents=@('LICENSE.txt','LICENSE.en.txt','THIRD-PARTY-NOTICES.md','PUBLICATION.md','README.md','ReadMe(KR).MD','ReadMe(EN).md','FFmpeg-SETUP.txt')
foreach($name in $native){if(!(Test-Path -LiteralPath (Join-Path $sourceRoot "native/$name") -PathType Leaf)){throw "Required native build input missing: $name"}}
$entries=@(foreach($file in Get-ChildItem -LiteralPath $sourceRoot -Recurse -File -Force){
    $relative=$file.FullName.Substring($sourceRoot.Length+1).Replace('\','/')
    # Vendor trees keep build folders such as jpegli/tools; only drop repository data.
    $excluded=if($relative.StartsWith('native/vendor/')){'(^|/)\.git(/|$)'}else{'(^|/)(bin|obj|\.vs|\.git|tools|Recordings|QA|dist|publication|work|Cache)(/|$)'}
    if($relative -match $excluded -or $relative -eq 'licenses/FFmpeg-build-info.json'){continue}
    $top=!$relative.Contains('/')
    if($relative -in @('DisplayRecoveryReviewTests.cs','RecoveryUiTests.cs','FlacAudioTests.cs','LosslessRecoveryTests.cs')){continue}
    if($top -and $relative -match '^Release\d+\w*Tests\.cs$'){continue}
    $include=$top -and ($file.Extension.ToLowerInvariant() -in @('.cs','.csproj','.sln','.ico','.manifest','.props','.targets','.ps1','.resx') -or $relative -in $documents -or $relative -in @('.gitignore','FreedomSnapRec.example.ini','FreedomSnapRec2(Multi run example).bat'))
    $include=$include -or ($relative.StartsWith('native/') -and ($file.Extension.ToLowerInvariant() -in @('.cpp','.c','.h','.hpp','.def','.ps1','.md','.txt','.rc','.asm','.s') -or $file.Name -in @('Makefile','makefile') -or ($relative -in @($native | ForEach-Object {"native/$_"}))))
    $include=$include -or $relative.StartsWith('native/vendor/')
    $include=$include -or $relative -eq 'Icon/FreedomSnapRec.ico'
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
    try{foreach($item in $entries){$entry=$zip.CreateEntry('FreedomSnapRecSource/'+$item.Relative,[IO.Compression.CompressionLevel]::Optimal);$output=$entry.Open();try{$inputFile=[IO.File]::OpenRead($item.File);try{$inputFile.CopyTo($output)}finally{$inputFile.Dispose()}}finally{$output.Dispose()}}}finally{$zip.Dispose();$stream.Dispose()}
    Move-Item -LiteralPath $temporary -Destination $zipPath -Force
}finally{if(Test-Path -LiteralPath $temporary){Remove-Item -LiteralPath $temporary}}
Get-FileHash -LiteralPath $zipPath -Algorithm SHA256
