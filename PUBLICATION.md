# 공개·배포 안내 / Publication notes
목차: [배포판 구분](#배포판-구분) · [프로젝트 자체 조건](#프로젝트-자체-조건) · [배포 ZIP 만들기](#배포-zip-만들기) · [FFmpeg를 나중에 동봉하려는 경우](#ffmpeg를-나중에-동봉하려는-경우)

Contents: [Editions](#editions) · [Project license](#project-license) · [Creating distribution ZIPs](#creating-distribution-zips) · [Bundling FFmpeg later](#bundling-ffmpeg-later)

## 배포판 구분

공개 기본 배포본은 **NoFFmpeg**입니다. FFmpeg/ffprobe와 tools의 외부 도구
실행파일·DLL을 넣지 않습니다. 실행 중 프로그램의 준비 기능으로 사용자가
다운로드하거나 기존 경로를 지정합니다. 이 문서는 로컬 개발 폴더에 설치된
특정 FFmpeg 버전이나 과거 시험 파일을 공개 배포본에 포함한다고 뜻하지 않습니다.

- 일반판: .NET 10 Desktop Runtime(x64)이 별도로 필요합니다.
- .NET 포함판: 선택한 .NET 런타임을 포함하며, 해당 런타임의 라이선스와
  제3자 고지도 함께 보존해야 합니다. 예전 시험판을 최신 정식판으로 표기하지 않습니다.
- 두 판 모두 FFmpeg 미동봉이며 실행파일과 필요한 캡쳐 DLL, 게임 후킹 DLL/호스트,
  언어·도움말, 테마, 아이콘, 셔터음 및 라이선스 고지를 함께 배포합니다.

## 프로젝트 자체 조건

LICENSE.txt의 「무료 사용 및 수익화 제한 소스 공개 라이선스」를 적용합니다.
LICENSE.en.txt는 영어 번역이며 해석이 다르면 한국어 문서가 우선합니다.
이 라이선스는 OSI 승인 오픈소스 라이선스가 아닙니다.

- 개인·기업·단체 무료 사용 및 업무용 사용, 수정·무료 재배포 허용
- 프로그램·수정본 판매, 유료 번들·서비스 포함 및 배포 연계 수익화 제한
- 유료 설치 대행·설정·지원·유지보수 제한
- 녹화 영상·녹음·스크린샷 결과물의 판매·수익화 허용
- 저작권·라이선스 고지 유지 및 수정본 표시

외부 구성요소 자체의 권리는 각 라이선스를 따릅니다. 프로젝트의 제한을
FFmpeg, MIT 구성요소, .NET 또는 CC BY 셔터음의 독립적인 권리에 덧붙이지 않습니다.
구성요소 목록과 전문 위치는 THIRD-PARTY-NOTICES.md를 참조하세요.

## 배포 ZIP 만들기

소스 폴더에서 다음 스크립트를 사용합니다.

```powershell
powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\package-runtime.ps1
powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\package-source.ps1
```

위 실행 정책은 해당 PowerShell 프로세스에만 적용하며 시스템 설정을 영구 변경하지 않습니다.
두 스크립트 모두 원본 사용자 INI를 지우거나 수정하지 않습니다. 공개 ZIP에서는
개인 INI·영역/녹화 프리셋·녹화물·캐시·진단 로그·PDB·구 DLL 보관본·외부 tools를 제외합니다.
라이선스·언어·Themes·sound(셔터음 출처 포함)와 실제 필요한 GameHookHost.x64/x86.exe는 보존합니다.
공개 전에 생성한 ZIP의 내용과 실행파일 버전을 확인하세요.

소스 ZIP은 빌드에 필요한 프로젝트/소스·기본 테마·리소스와 현재의 자체 네이티브
캡쳐 DLL/게임 후킹 DLL/호스트를 포함합니다. 관리 코드 빌드는 .NET 10 SDK에서
`dotnet publish -c Release`로 수행합니다. C++ 부분을 다시 빌드하려면 VS2022 C++
도구와 Windows SDK를 설치하고 native/build.ps1의 환경 경로를 맞추세요.
배포되는 네이티브 바이너리와 수정한 C++ 소스를 혼동하지 말고 변경 시 다시 빌드하세요.

## FFmpeg를 나중에 동봉하려는 경우

동봉은 별도의 배포 검토가 필요합니다. 실제 바이너리의 `-version`과 `-L`로
GPL/LGPL 및 빌드 옵션을 확인하고, 그 빌드와 의존성에 정확히 대응하는 소스,
패치와 빌드 자료를 라이선스가 허용하는 방식으로 제공해야 합니다.
출처 링크, GPL 전문, 프로그램 자체 소스 공개만으로 이 준비가 끝나지는 않습니다.
현재 NoFFmpeg 패키징 스크립트는 동봉 배포를 준비하거나 인증하지 않습니다.
로컬 licenses/FFmpeg-build-info.json은 관찰 기록이며 공개 ZIP에는 넣지 않습니다.

별도 프로세스 호출이라는 기술적 구조만으로 모든 결합·특허 쟁점이 자동 해결된다고
주장하지 않습니다. 코덱·콘텐츠·상표 등 제3자 권리 문제도 별개입니다.
공식 참고: https://ffmpeg.org/legal.html

## Editions
Public NoFFmpeg packages omit FFmpeg, ffprobe and external tool executables and DLLs from the tools folder. Users download them through setup or select an existing installation. A version installed on a developer’s computer or a file used for testing is not part of the public package.

- The framework-dependent edition requires .NET 10 Desktop Runtime (x64).
- The self-contained edition includes its selected runtime. Keep the runtime license and third-party notices with it. Label earlier test builds accurately.
- Both editions include the executable, required capture DLLs, game-hook DLLs and hosts, language and help files, themes, icons, shutter sound and license notices.

## Project license
LICENSE.txt contains the project’s source-available license for free use with monetization restrictions. LICENSE.en.txt is its English translation. If interpretations differ, the Korean text takes precedence. The license is not OSI-approved.

- Individuals, companies and organizations may use the program free of charge, including for business. Modification and free redistribution are permitted.
- Restrictions apply to selling the program or modified versions, including them in paid bundles or services, and monetizing their distribution.
- Restrictions also apply to paid installation, configuration, support and maintenance.
- You may sell or monetize the videos, audio recordings and screenshots you create.
- Retain copyright and license notices and identify modified versions.

Third-party components retain their own licenses. The project’s restrictions do not extend to independent rights under the FFmpeg, MIT, .NET or CC BY shutter sound licenses. See THIRD-PARTY-NOTICES.md for the list of components and full license texts.

## Creating distribution ZIPs
Run these commands from the source folder.

```powershell
powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\package-runtime.ps1
powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\package-source.ps1
```

The execution policy applies only to that PowerShell process. Both scripts preserve the original user INI. Public ZIPs exclude personal INI files, recording area and recording settings presets, recordings, caches, diagnostic logs, PDBs, archived DLLs and external tools. They retain licenses, language files, Themes, sound (including attribution) and the required GameHookHost.x64.exe and GameHookHost.x86.exe. Before publishing, check the contents of the ZIP and the executable version.

The source ZIP includes the project and source files, default themes, resources and the project’s current native capture and game-hook DLLs and hosts. Build the managed code with the .NET 10 SDK using `dotnet publish -c Release`. To rebuild the C++ components, install the VS2022 C++ tools and the Windows SDK and adjust the environment paths in native/build.ps1. Rebuild the native binaries whenever you change their C++ source.

## Bundling FFmpeg later
Review any proposed bundle separately. Use the actual binary’s `-version` and `-L` options to check the build options and GPL/LGPL terms. Provide the source, dependencies, patches and build materials corresponding to that exact build as required by its license. A source link, the GPL text or publication of the application’s own source alone does not meet all these requirements. The NoFFmpeg scripts neither prepare nor certify a bundled distribution. The local licenses/FFmpeg-build-info.json is an observation record and is excluded from public ZIPs.

Invoking FFmpeg as a separate process does not by itself settle all integration or patent questions. Third-party rights involving codecs, content and trademarks are separate matters. See [FFmpeg license information](https://ffmpeg.org/legal.html).
