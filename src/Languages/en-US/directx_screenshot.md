# DirectX screenshots

Save a game's DirectX frame as a screenshot. An obscured window can be captured as long as the game continues presenting frames.

- **DirectX screenshot hotkey**: captures the selected game when a game window is selected manually. Otherwise, it uses the foreground game, or retains the selected game if SnapRec is in the foreground. Your recording target is not changed.
- **Screenshot button and recording-area screenshot hotkey**: capture the selected game when the recording target is a game window. Automatic detection uses the foreground game.
- Existing screenshot settings control the folder, file name, PNG/JPEG format, JPEG quality and chroma subsampling, and cursor inclusion.
- Screenshots also work during recording. They contain the game frame; SnapRec's webcam, text, drawing and FPS recording overlays are not composited into the image.

**HDR screens**

If an HDR recording connection is already open, or HDR is enabled in the selected recording configuration, supported DX11/DX12 HDR frames are tone-mapped to SDR. PNG/JPEG output does not preserve the HDR source or HDR10+ metadata. Brightness is not guaranteed to match an HDR display.

Capture may fail if a minimized game stops rendering, or permissions, protection features, overlays or the game's implementation prevent connection. It never substitutes a desktop screenshot. The most recently presented frame is used, so a game that has stopped rendering may produce an unchanged image. If no frame is received from certain DirectDraw games, SnapRec tries Windows window capture of the same foreground window.

Automatic detection verifies target frames when recording is requested. Switching to another application while idle does not install a hook DLL. DirectX hooking is currently unavailable for applications with hardware-enforced stack protection (CET); use window or display capture instead.

directx_screenshot.md
