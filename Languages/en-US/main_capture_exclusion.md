**Choose whether to exclude the main window from screen captures.**
The recording-area window is marked for Windows capture exclusion. Whether other programs honor it depends on their capture method.

**When checked**
Applies Windows capture exclusion to the main window. It affects this program and supported external screen capture tools. The main window may appear to disappear from an external tool's capture selection view. It is not a security feature guaranteeing exclusion from every capture method.

**When applied**
Saving in Settings (gear icon) applies the option immediately in memory. The INI is written on normal exit or explicit settings save in the main window. It cannot be changed during recording.
Exclusion of the recording-area window and window-selection outline is separate from this main-window option.

**Including the recording-area window in screenshots**
In the Recording tab, enable the option to include the recording-area window in screenshots only. Supported screenshots taken by this application then include the recording-area window, drawing toolbar, and drawn content. This does not include the area window or toolbar UI in recorded video. It does not apply to DirectX screenshots, which save game frames directly. The window-selection outline remains excluded.

File: main_capture_exclusion.md
