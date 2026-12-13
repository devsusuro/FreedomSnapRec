**Static build**
FFmpeg libraries are included in the executable, simplifying DLL management. Executables are generally larger. Both ffmpeg.exe and ffprobe.exe are used.

**Shared build**
Executables and DLLs are used together. The executable is smaller; total size and additional runtime requirements depend on the build.

**Download and updates**
Both GPL builds include x264. The x265 option is disabled if FFmpeg lacks libx265. Setup selects the newest numbered release available for your build type and skips development builds (master). Changes at the download provider, discontinued builds or network problems may prevent downloads. Full compatibility with future builds is not guaranteed. You can instead download manually and select ffmpeg.exe. Setup saves the license (FFmpeg-LICENSE.txt) and download details (FreedomSnapRec-download.json) in the installation folder.

** Tested FFmpeg Version **
During the program's development, it was tested using the **FFmpeg 9.0 GPL (shared/dynamically linked)** version.


*File name : ffmpeg_setup.md
