# Freedom SnapRec
[한국어 도움말](<ReadMe(KR).MD>) | [English Help](<ReadMe(EN).md>)

Freedom SnapRec records screens and games and takes screenshots on Windows. Run `FreedomSnapRec.exe`.

## Contents
[Getting started](#getting-started) · [Settings and help](#settings-and-help) · [License](#license)

## Getting started
- Use Windows x64. Feature availability depends on your GPU, driver and the application you capture.
- The framework-dependent edition requires .NET 10 Desktop Runtime (x64). The self-contained edition includes the runtime.
- Both editions obtain FFmpeg and ffprobe separately. At first launch, download the tools or select an existing installation. You can also select the folder in Settings → Tools. Please refer to [FFmpeg setup guide](FFmpeg-SETUP.txt) for information regarding licenses and similar matters.

■ This program is released in two versions: one that includes the Microsoft .NET library and one that does not. To run the version without .NET, you must have the "Microsoft .NET 10 Desktop Runtime (x64)" installed on your PC.
* Official download page: https://dotnet.microsoft.com/en-us/download/dotnet/10.0

■ This program uses FFmpeg—a well-known codec suite—for recording.
 When you run it, a screen for downloading and specifying the path appears, but if you download it manually :

* Where to download FFmpeg:
https://github.com/BtbN/FFmpeg-Builds/releases/tag/latest

* You will see four files. Briefly: the "gpl" or "lgpl" designation refers to the license type, while files labeled "-shared" are dynamically linked versions (which require the included .dll files to be copied as well).

▶ Download the GPL-licensed version, extract the contents, and move the following files from the `\bin` subfolder into the `<program folder>\tools\` directory:
- ffmpeg.exe
- ffprobe.exe
(If you are using the dynamically linked version, you must also copy the accompanying .dll files.)
(The GPL version is required to use the built-in x264 and x265 software encoders; these are excluded from the LGPL version.)

* You can also adjust the paths for these files under "Settings" (gear icon) -> "Tools."


Keep the extracted files together. DX capture requires the game-hook DLLs and both hosts, `GameHookHost.x64.exe` and `GameHookHost.x86.exe`. If antivirus software blocks them, check its detection history and verify the files’ origin. You can also use regular recording.

## Settings and help
By default, settings are saved in `FreedomSnapRec.ini` next to the executable. To use a separate profile, launch the program with the following command. Only one instance can use a given INI at a time.

```text
FreedomSnapRec.exe --config "D:\Profiles\game.ini"
```

 I have included a file named "FreedomSnapRec2(Multi run example).bat" as an example of a batch file for multiple instances. This file is designed for running multiple instances and utilizes "FreedomSnapRec2.ini."

Use the **?** buttons in the main window and settings for help on individual options. The help and program information are in `Languages/ko-KR` and `Languages/en-US`. Public archives exclude user INI files, saved recording areas and recording presets. See the in-app help for tested configurations and limitations of advanced HDR and DX features.

## License
The project is source-available under a license that permits free use and restricts monetization. It is not OSI-approved open source software. The official terms are in LICENSE.txt, with an English translation in LICENSE.en.txt. You may monetize videos, audio recordings and screenshots you create.

Third-party components retain their own licenses. Keep THIRD-PARTY-NOTICES.md, the licenses folder and the shutter sound attribution with the program. See the [publication notes](PUBLICATION.md) for source build and distribution instructions.

JPEG capture uses the bundled Jpegli or libjpeg-turbo encoder in FreedomSnapRec.Imaging.dll. This software is based in part on the work of the Independent JPEG Group. See the [third-party notices](THIRD-PARTY-NOTICES.md) and [license folder](licenses/) for their independent licenses.
