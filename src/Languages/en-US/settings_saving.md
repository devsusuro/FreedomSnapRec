# === Settings, multiple instances and recording targets ===
Settings are saved when you click 'Save changed settings' or close the program normally.

Shortcut changes apply immediately, but the INI is written only at those save points.

**Recording with encoder advanced options open**
Recording uses the values currently displayed in the dialog. A successful start commits those values in memory and displays 'Recording started with the current settings.' Options are disabled during recording and saving; Apply and Cancel remain available to close the dialog. Cancel after recording starts does not undo the committed values. A failed start does not commit them. The notice clears and options become available again when recording and saving finish.

**Separately saved files**
Saved recording areas/resolutions, recording-setting presets and theme files are written separately by their save/edit commands. They do not follow the profile INI save timing.

**Multiple instances (specifying an INI file)**
You can run multiple instances without copying the program to another folder.
Specify a profile path, for example: FreedomSnapRec.exe --config "D:\Profiles\game.ini". Settings and shortcuts are saved to each INI. Two instances cannot use the same INI. Assign different shortcuts to different instances.
If the configuration file does not exist, SnapRec creates it on normal exit or explicit settings save.

- Saved recording areas are stored in FreedomSnapRec_Areas.ini. The program uses the file in the same folder as the INI specified with --config.
Instances using INI files in the same folder therefore share the saved-area file. Instances using INI files in different folders manage their saved areas separately.

A multiple-instance example, **FreedomSnapRec2(Multi run example).bat**, is included next to the executable. It launches the program using FreedomSnapRec2.ini as its configuration file.

**Configuration file**
Settings are saved to FreedomSnapRec.ini or the INI specified with --config.
To restore defaults, click 'Reset all settings' in Settings (gear icon), or close the program, delete FreedomSnapRec.ini, and restart. If you use --config, delete the specified configuration file instead.

**Configuration files from other people**
A configuration file contains the paths of the FFmpeg tools folder and the output folder. Use only configuration files you trust.
If the FFmpeg tools folder in the file is a shared folder on another PC or a network drive, the program asks at startup whether it may run ffmpeg.exe and ffprobe.exe from that folder. Choose No if you did not set that folder yourself; the program reverts to the default folder (.\tools).

**== Recording ==**
**Capture target → Existing rectangular area**
Use the main window's 'Hide recording area' button or its shortcut to show or hide the window.

**Capture target → Specific window**
After selecting a window, the normal adjustable recording-area overlay is not displayed, including when the show/hide shortcut is pressed. Minimized/hidden windows and this FreedomSnapRec instance's own windows are excluded from the list. Restore a window and reopen the list to select it.

**Capture target → Game window DirectX (experimental)**
Captures frames rendered through DirectX directly. (Other recording modes record the window as displayed by Windows.) You can detect the game window automatically or select it manually.
Recording continues even when another window covers the DirectX window.
For some older games, capture may be available at the original resolution instead of the enlarged full-monitor resolution.

Not all games have been tested.

For some DirectDraw games, DX screenshots try Windows window capture if a DirectX frame cannot be obtained.
Use a DirectX screenshot to capture the original game resolution when available. An entire-monitor screenshot uses the current resolution of the monitor containing the pointer.

Text and webcam previews and the drawing toolbar are hidden when there is no target game window. They follow the window when a target is available, and hide again if it is closed, hidden, or minimized. Their on/off preferences and placement values are retained.

**Antivirus software may block the DirectX hooking helper**
Your antivirus may block GameHookHost.x64.exe or GameHookHost.x86.exe. To use DirectX capture, allow the trusted helper files if they have been blocked. In the .NET self-contained edition, antivirus software may block the main executable itself.
Alternatively, use a normal recording mode instead of DirectX recording.

**FPS display in DirectX fullscreen**
Drawing FPS directly inside the game works with supported SDR output from DX8, DX9/9Ex, DX10/10.1, DX11 and DX12, and confirmed PQ/FP16 scRGB HDR output from DX11 and DX12. Older Direct3D and DirectDraw use supported RGB fullscreen Flip output.
DX8 requires observed device creation or reset information before native display is available. Unsupported conditions, including some DX8/DX9 Flip modes, DX8/DX9 multisampling, and DirectDraw 8-bit palettes or windowed mode, use a separate overlay window. FPS visibility over exclusive fullscreen is therefore not guaranteed in these conditions. Compatibility varies by game.
FPS colors inside the game follow the actual input color space, independently of the selected HDR10, HLG or HDR10+ recording output format.
Including FPS in the saved video in the record-FPS state is handled separately from its on-screen display. FPS can appear in the saved video even when the number is not visible over the game.

**Detailed behavior**
Window mode uses Windows Graphics Capture. The capture-method field automatically selects WGC. Returning to another mode restores the previous screen-capture method.

The selected window's position is tracked without displaying an area overlay. Manual movement/resizing of the normal area overlay does not apply.
Output dimensions are fixed when recording starts. Resizing the target window during recording may result in cropping, padding or scaling, so keeping its size unchanged is recommended. Minimizing may hold the last frame; closing the window or losing capture access may end recording with an error.
Window capture does not guarantee successful recording of protected content or every application.

The INI stores the mode, window title and process name. Window handles are not reused.
At startup, the program restores a unique match by title and process. If the target is unavailable, it displays a notice and switches to the existing rectangular area. The same fallback applies when a selected window disappears before recording starts.