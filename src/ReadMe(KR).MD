# 프리덤 SnapRec
[한국어 도움말](<ReadMe(KR).MD>) | [English Help](<ReadMe(EN).md>)

Windows용 화면·게임 녹화 및 스크린샷 프로그램입니다. 실행 파일은 `FreedomSnapRec.exe`입니다.

## 목차
[실행 준비](#실행-준비) · [설정과 도움말](#설정과-도움말) · [라이선스](#라이선스)

## 실행 준비
- Windows x64 환경을 사용합니다. 기능별 지원 여부는 GPU·드라이버·대상 프로그램에 따라 다릅니다.
- 일반판은 .NET 10 Desktop Runtime(x64)을 별도로 설치합니다.
- .NET 포함판은 해당 .NET 런타임을 별도로 설치하지 않아도 됩니다.
- 두 판 모두 FFmpeg/ffprobe 미동봉입니다. 처음 실행할 때 다운로드하거나 기존 경로를 지정합니다.
  설정 → 사용 도구에서도 경로를 지정할 수 있습니다. 라이센스 등의 사항은 [FFmpeg 설치 안내](FFmpeg-SETUP.txt)를 참조하세요.

 ■ 이 프로그램은 MS 라이브러리인 닷넷(.NET) 포함버전과 미포함 버전이 같이 릴리즈 됩니다. 닷넷 미포함 버전을 실행하기 위해서는 PC에 「Microsoft .NET 10 Desktop Runtime (x64)」 이 필요합니다.
* 공식 다운로드 페이지 : https://dotnet.microsoft.com/en-us/download/dotnet/10.0

 ■ 이 프로그램은 녹화에, 알려진 코덱 프로그램인 FFmpeg를 사용합니다.
 실행시 다운로드 및 경로지정이 화면을 띄워 줍니다만, 직접 다운로드 한다면 : 

 * ffmpeg 다운로드하는 곳 : 
https://github.com/BtbN/FFmpeg-Builds/releases/tag/latest

 * 파일 4개가 보이는데, 간략설명 : 파일명에 gpl/lgpl 은 라이센스 차이일 뿐이며, '-shared' 가 붙은건 동적컴파일 버전(같이 들어있는 dll도 같이 복사 필요) 입니다.

 ▶ 높은 라이센스인 gpl 버전을 다운로드 -> 압축을 풀고 하위폴더 \bin의 파일 중 다음 파일들을  <이 프로그램 폴더>\tools\ 에 넣습니다.
- ffmpeg.exe
- ffprobe.exe
 (동적 컴파일 버전이면 dll 파일들이 같이 들어있으니 dll 파일들도 같이넣어야 합니다.)
 (프로그램 내 SW인코더인 x264, x265를 쓰려면 gpl 버전이 필요합니다. lgpl 버전에서는 이 인코더가 빠져 있습니다)
 
 * 위 파일들의 경로는 '설정(톱니바퀴)' -> '사용 도구' 에서 변경할 수도 있습니다.


압축을 푼 폴더의 파일들을 함께 유지하세요. DX 캡쳐에는 게임 후킹 DLL과
GameHookHost.x64.exe / GameHookHost.x86.exe가 필요합니다. 백신이 이를 차단한 경우
탐지 기록과 파일 출처를 확인하세요. 일반 녹화를 대안으로 사용할 수 있습니다.




## 설정과 도움말
기본 설정은 실행파일 옆 FreedomSnapRec.ini에 저장합니다. 별도 설정파일을 쓰려면
다음처럼 실행합니다. 같은 INI를 사용하는 중복 실행은 제한합니다.

```text
FreedomSnapRec.exe --config "D:\Profiles\game.ini"
```

 다중실행 배치파일 예시로 「FreedomSnapRec2(Multi run example).bat」 파일을 뒀습니다. FreedomSnapRec2.ini 를 사용하는 다중실행 용 파일입니다.

메인창과 설정의 '?' 버튼에서 항목별 도움말을 확인할 수 있습니다.
언어별 도움말과 프로그램 정보는 Languages/ko-KR, Languages/en-US에 있습니다.
사용자 INI, 저장한 영역 및 녹화 설정은 공개 ZIP에 넣지 않습니다.
고급 HDR·DX 기능의 확인 범위와 제한은 프로그램 도움말을 참조하세요.

## 라이선스
프로그램 자체는 무료 사용 및 수익화 제한 소스 공개 라이선스를 적용합니다.
OSI 승인 오픈소스 라이선스가 아닙니다. 정식 조건은 LICENSE.txt,
영어 번역은 LICENSE.en.txt입니다. 녹화·녹음·스크린샷 결과물은 수익화할 수 있습니다.
외부 구성요소에는 각자의 조건이 적용됩니다. THIRD-PARTY-NOTICES.md,
licenses 폴더와 셔터음 출처 문서를 함께 보존하세요.
소스 빌드와 공개 배포 안내는 [공개·배포 안내](PUBLICATION.md)에 있습니다.

JPEG 캡처에는 FreedomSnapRec.Imaging.dll에 포함된 Jpegli 또는 libjpeg-turbo 인코더를 사용합니다. 이 소프트웨어는 일부 Independent JPEG Group의 작업을 기반으로 합니다. 각 구성요소의 라이선스는 [제3자 고지](THIRD-PARTY-NOTICES.md)와 [라이선스 폴더](licenses/)를 참조하세요.
