# FreedomSnapRec 0.19.125 Windows x64 릴리즈 빌드
.NET 10 Windows Desktop 개발 구성과 프로젝트의 NuGet 패키지를 준비한 뒤 이 폴더에서 실행합니다. 게시 경로는 소스 밖에 둡니다.

~~~powershell
dotnet publish FreedomSnapRec.csproj -c Release -r win-x64 --self-contained false -p:DebugType=None -o ../publish-framework
dotnet publish FreedomSnapRec.csproj -c Release -r win-x64 --self-contained true -p:RuntimeFrameworkVersion=10.0.16 -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o ../publish-self
~~~

두 배포판에 Languages, Themes, licenses, sound, Icon/FreedomSnapRec.ico, 다중 실행 예제 BAT와 ScreenRecorderLib.dll을 둡니다. 일반판에만 native 폴더의 제품 DLL·EXE 8개를 별도로 둡니다. 포함판은 EXE에 해당 8개가 들어 있으며 런타임 고지를 licenses/dotnet-10.0.16에 추가합니다. FFmpeg 설치는 FFmpeg-SETUP.txt를 참고하세요.
