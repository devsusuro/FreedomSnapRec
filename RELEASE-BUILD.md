# FreedomSnapRec 0.18.079 Windows x64 릴리즈 빌드
.NET 9 Windows Desktop 개발 구성과 프로젝트의 NuGet 패키지를 준비한 뒤 이 폴더에서 실행합니다. 게시 경로는 소스 밖에 둡니다.

~~~powershell
dotnet publish FreedomSnapRec.csproj -c Release -r win-x64 --self-contained false -p:DebugType=None -o ../publish-framework
dotnet publish FreedomSnapRec.csproj -c Release -r win-x64 --self-contained true -p:RuntimeFrameworkVersion=9.0.23 -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o ../publish-self
~~~

두 배포 폴더에 Languages, Themes, licenses, sound, 아이콘, 다중 실행 예제 BAT와 native 폴더의 제품 DLL·EXE 8개를 함께 둡니다. 포함판에도 미포함판과 동일한 외부 문서와 리소스를 두고 동봉한 .NET 런타임의 라이선스 고지를 licenses/dotnet-9.0.23에 추가합니다. FFmpeg는 FFmpeg-SETUP.txt를 따릅니다. 배포판에는 개발 진단용 번호별 테스트와 이를 참조하는 복구 UI·디스플레이 리뷰 진단을 제외했습니다.
