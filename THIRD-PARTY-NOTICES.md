# Third-party notices / 외부 구성요소 고지

This notice describes the public **NoFFmpeg** distribution. FFmpeg/ffprobe and
their companion libraries are not included. The licenses below apply to the
respective third-party components, independently of the original Project code.
The Project's no-sale, advertising, donation and paid-service restrictions do
not restrict recipients' independent rights in those components.

## NAudio.Core / NAudio.Wasapi 2.2.1 — MIT
Copyright 2020 Mark Heath.
License: licenses/NAudio-MIT.txt
Source: https://github.com/naudio/NAudio/tree/v2.2.1

## JPEG encoders in FreedomSnapRec.Imaging.dll

Jpegli (JPEG XL Project Authors, BSD-3-Clause) and libjpeg-turbo 3.2.1
(IJG/BSD-style terms) are statically linked into the JPEG image module.
Jpegli revision: c7d342c25d3587ac0110c915989ad94f414b6c8d.
Sources: https://github.com/google/jpegli and https://github.com/libjpeg-turbo/libjpeg-turbo/tree/3.2.1
Licenses: licenses/Jpegli-BSD.txt, licenses/libjpeg-turbo-LICENSE.txt,
licenses/libjpeg-turbo-README.ijg.txt.

This software is based in part on the work of the Independent JPEG Group.

Google Highway revision 271a9a0ed9de1232d9117f1572c3fe28f8542ec1 supplies
Jpegli's SIMD dispatch. Its upstream Apache-2.0/BSD-3-Clause license choices
and other retained notices appear in licenses/Highway-LICENSE.txt.
Source: https://github.com/google/highway/tree/271a9a0ed9de1232d9117f1572c3fe28f8542ec1
The vendored build inputs also retain skcms revision
96d9171c94b937a1b5f0293de7309ac16311b722 (BSD-3-Clause),
with its notice in licenses/skcms-BSD.txt.
No JPEG codec is installed globally; PNG continues to use Windows WIC.

## ScreenRecorderLib 7.0.1 — MIT
Copyright (c) 2017 Sverre Skodje.
License: licenses/ScreenRecorderLib-MIT.txt
Source: https://github.com/sskodje/ScreenRecorderLib
NuGet package: https://www.nuget.org/packages/ScreenRecorderLib/7.0.1

## Microsoft Detours 4.0.1 — MIT
Copyright (c) Microsoft Corporation. All rights reserved.
The DirectX game-capture helper and hook binaries use Microsoft Detours.
License: licenses/Microsoft-Detours-MIT.txt
Source: https://github.com/microsoft/Detours/tree/v4.0.1
The source package retains the upstream notices in native/detours/.

## NVIDIA NVENC API header 13.1 — MIT
Copyright (c) 2010–2026 NVIDIA Corporation.
License: licenses/NVIDIA-NVENC-header-MIT.txt
Header: native/third_party/nvEncodeAPI.h
Upstream: https://github.com/FFmpeg/nv-codec-headers/blob/master/include/ffnvcodec/nvEncodeAPI.h
Header SHA-256: 8776fddcb8febc6aec4d73989b1f21831eb30306bc583da55b4bf0c14a1dc228
The header license applies to the header, not to NVIDIA's drivers or an entire SDK.
No NVIDIA driver DLL is bundled; the installed system driver supplies the encoder API.

## Microsoft .NET executable host / self-contained runtime
The Windows executable includes the .NET executable host. The normal package
requires a separately installed .NET 10 Desktop Runtime (x64). A self-contained
edition also includes its selected .NET runtime files.
The host notices supplied with the installed .NET SDK are retained in
licenses/dotnet-host-10.0.16/LICENSE.txt and THIRD-PARTY-NOTICES.txt.
These were copied from the .NET 10.0.405 SDK distribution used for this build.
Self-contained packages must additionally retain the license and third-party
notices from the exact .NETCore and WindowsDesktop runtime packs used to publish them.
Do not replace runtime license texts with the Project license or assume that
every Microsoft binary has the same licensing terms as the source repository.
Official information: https://github.com/dotnet/core/blob/main/license-information.md

## Shutter sounds — CC BY 4.0
Publisher/credited creator: -라일락- / 무료 소리 창고 (Free Sound Storage).
Original collection: 카메라 찰칵 효과음 무료 다운로드, published 2020-12-04.
Source: https://pgtd.tistory.com/283
The source page displays Creative Commons Attribution 4.0 International:
https://creativecommons.org/licenses/by/4.0/
License text: licenses/CC-BY-4.0.txt
The files sound/shutter1.wav through shutter7.wav are converted/edited versions
of the seven single-shutter samples. Filenames, format and lengths differ
from the source MP3 files; the original publisher does not endorse this program.
File-by-file source links and modification information:
sound/셔터음 출처(Source of the shutter sound).txt
These sounds retain their CC BY rights; the Project's monetization restrictions
do not apply to the sounds themselves.

## FFmpeg / ffprobe — separately obtained external tools
The application invokes these tools as external processes and does not link
libavcodec/libavformat into its own executable. Public NoFFmpeg archives omit
all FFmpeg executables and companion DLLs.
The built-in downloader selects GPLv3-or-later builds from FFmpeg-Builds.
User-supplied builds may have different licenses. The license of the actual
build, not the application name, determines the applicable terms.
Convenience copies: licenses/FFmpeg-GPL3.txt and FFmpeg-LGPL3.txt.
Upstream legal information: https://ffmpeg.org/legal.html
Build provider: https://github.com/FFmpeg-Builds/FFmpeg-Builds
See PUBLICATION.md before redistributing any FFmpeg binary. License files,
source links and an application source ZIP alone are not a complete substitute
for the corresponding-source obligations of a bundled FFmpeg build.

### Video codecs and patents / 영상 코덱과 특허

The separate GPL builds offered by the downloader include [x264](https://www.videolan.org/developers/x264.html)
and [x265](https://www.x265.org/). Each encoder retains its own copyright and license.
Setup saves the build license as `FFmpeg-LICENSE.txt` and download details as
`FreedomSnapRec-download.json` in the selected tools folder.

The FreedomSnapRec license does not grant rights to third-party codec patents.
H.264/AVC and H.265/HEVC may require separate patent licenses depending on
jurisdiction and use, including when using hardware encoders.
See the [FFmpeg patent FAQ](https://ffmpeg.org/legal.html) and [x265 licensing FAQ](https://www.x265.org/).

별도로 다운로드하는 GPL 빌드에는 x264와 x265가 포함되며 각 인코더의 저작권과 라이선스가 적용됩니다.
설치 폴더의 `FFmpeg-LICENSE.txt`에서 해당 빌드의 라이선스를 확인할 수 있습니다.
FreedomSnapRec의 사용 허가에는 제3자의 코덱 특허 사용권이 포함되지 않습니다.
하드웨어 인코더를 포함해 H.264/AVC 및 H.265/HEVC를 사용할 때는 국가와 이용 방식에 따라
별도 특허 허가가 필요할 수 있습니다.
Local tools inventory records are excluded from public archives and do not
certify the source, provenance or redistribution readiness of those binaries.

## Design references
OBS Studio graphics-hook sources were consulted as design references.
No OBS implementation source is included in this distribution. This statement
does not grant permission to relicense OBS's GPL implementation under the Project license.

한국어 요약: 프로그램 자체에는 LICENSE.txt를 적용하고, 외부 구성요소에는
각자의 원래 조건을 적용합니다. FFmpeg는 공개 기본 배포본에 동봉하지 않습니다.
MIT 전문, .NET 고지와 셔터음의 CC BY 출처 고지를 함께 보존하세요.
