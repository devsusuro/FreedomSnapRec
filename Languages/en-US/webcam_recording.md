**Webcam compositing**
Enable the webcam icon and select Add webcam overlay (merge into video). Position, width/height, Crop, Blur and Mosaic are applied to screen frames before encoding. No separate webcam file is created. Audio follows the main recording settings.
Settings are fixed when recording starts. Portions outside the screen at sizes over 100% are clipped. Camera changes update variable-FPS recordings even when the desktop is static. Paused time is excluded.
Direct selection retains the selected CPU/GPU encoder. Compositing with Windows automatic uses FFmpeg Media Foundation encoders (h264_mf/hevc_mf). Request HW encoding checks a hardware Media Foundation encoder first and checks a software Media Foundation encoder if unavailable; GPU use or a particular vendor is not guaranteed. Existing AV1/MPEG4 post-processing settings still apply.
Screen and audio recording begin without waiting for the webcam. Compositing begins with the first ready camera frame and is not applied retroactively. Preview and recording share the camera input. Scaling and effects add CPU work.

**Separate webcam recording**
Enable the webcam icon in the main window and select “Save webcam video as a separate file.” Select the overlay mode to composite it into the screen video as described below.
The webcam file contains video only, encoded with CPU H.264 into MP4. Audio remains in the main recording. Webcam quality follows the main video quality setting.
The webcam name uses the screen recording name followed by the configured suffix under Settings > File naming. Webcam-only recording uses the same suffix. Leave it empty to omit it. Existing files are never overwritten; a sequence number is added when needed.

**Synchronization**
The screen starts first while the camera prepares asynchronously. A separate webcam file starts with black video for the preparation interval to align with the screen timeline. No webcam file may be created if the camera is never enabled or recording ends before it is ready. Start, stop, and pause are coordinated; paused time is excluded from both videos. Device latency and frame intervals can still cause small timing differences.
In screen+webcam mode, webcam preparation and input failures show a warning while screen/audio recording continue. Separate-file failures preserve usable files and recovery sources; retry after ending the current recording. Screen/audio failures and disk-space limits retain their existing stop policy. Webcam-only recordings still stop on camera failure.

**Position and effects**
Drag the webcam image in the preview to position it. Choosing a corner after full size restores the previous overlay size.
A Blur or Mosaic slider value of 0 disables that effect. Select effect area opens a frozen webcam frame for rectangular selection. Cancel or Esc preserves the existing area.
Regions use webcam-relative coordinates. When both effects are enabled, blur is applied before mosaic. Effects appear in the preview and separate recording, without tracking moving subjects. Effects can increase CPU usage at higher resolutions.
Position and size apply to the composited recording and its desktop preview. The display checkbox sets initial preview visibility. The configured shortcut shows or hides only the preview. The separate file uses the selected camera input resolution, independently of overlay size.

**Record webcam only**
Select Record webcam only to save the camera in the selected video format. MP4, MKV and AVI use H.264, while WebM uses VP9. The computer audio and microphone switches determine which audio is included. Turn both off for video only. Local and global shortcuts can be assigned.
The separate webcam file created alongside a screen recording still contains video only.

**Resize the preview and effect regions**
Drag any webcam preview edge or corner to resize while preserving aspect ratio and updating the size slider. Drag inside to move it.
Effect selection rectangles support all four edges and corners with independent width and height, plus inside dragging to move.
Successful recordings no longer open a file list automatically. Click the completion message once to view the saved files.

**Visible area (Crop)**
Use Crop the webcam image to select a rectangle from the complete webcam frame. The selected part fills the existing display rectangle, creating a zoom effect. A selection with a different aspect ratio can appear stretched. Crop is applied to the preview and composited screen recording. Separate webcam recordings and webcam-only files still store the complete selected input resolution.

**Width and height**
100% fits the complete camera into the recording area. With Keep aspect ratio enabled, changing either dimension updates the other. Disable it to adjust width and height independently using sliders or edge dragging.

**Automatic input format**
Choose the supported resolution with the fewest pixels that covers both uncropped display dimensions. For example, 600×400 selects 640×480, while 600×490 selects 960×540, if supported by the device. At the same resolution, prefer the input FPS closest to the main FPS, then MJPG when otherwise equal. If no resolution covers both dimensions, use the largest supported resolution.
The text to the right shows the selected resolution, FPS, and input format. Changing display size recalculates the preview input. Recording calculates it again before starting, then fixes the format for that recording. Explicit manual selections are retained. Reducing Crop alone does not reduce the input resolution, preserving more detail for enlargement.

**150% enlargement and size reset**
Width and height each support 5–150%. Parts beyond the recording area are clipped. Keep aspect ratio links both dimensions; disabling it allows independent adjustment. An image pinned to a scene edge can expand toward the opposite side. Drag inside an enlarged image to adjust its position. Reset size restores both dimensions without changing position, Crop, or the aspect-ratio checkbox.

**Select all**
In Crop, Blur, and Mosaic selection dialogs, Select all selects the complete source image. Double-clicking within the image but outside the selection does the same. Apply commits the selection; Cancel preserves the prior settings. At small window widths only the hint is hidden; Select all, Apply, and Cancel remain available.

**Preview input transitions**
Automatic format selection updates its displayed result while resizing, but does not reopen the camera while a size slider or webcam image is being dragged. The final format is applied after dragging ends. The same device and input format are reused; returning to the original size cancels an unnecessary queued change.
When the input format changes, the last preview frame remains visible until the new input supplies a frame. Device errors remain visible and the same format can be retried. Leaving the tab or closing settings cancels a pending preview open. Recording input-format selection is unchanged.

**Reusing device and format queries**
Device lists and per-device input formats are cached in memory for this application run and reused by settings and recording startup. A cached result skips the same FFmpeg query; concurrent requests share one query.
Device-change notifications, Refresh device list, and changing camera settings invalidate the metadata. Failed or empty results are not reused. Missing selections trigger another check. FFmpeg path or file metadata changes use separate entries. This does not keep the camera on: camera input still needs to open and supply its first frame, but screen recording does not wait for it.

**Camera settings**
Camera settings, beside the device dropdown, opens the selected driver's property pages. Available controls, such as brightness, contrast, and exposure, and whether values persist depend on the device and driver. The button is disabled if no device or property pages are available. The preview remains active while the driver property dialog is open. Driver values are not copied into the FreedomSnapRec INI.
[Windows property pages (Microsoft documentation)](https://learn.microsoft.com/en-us/windows/win32/directshow/displaying-a-filters-property-pages)

**Webcam preview windows**
With the webcam enabled and overlay mode selected, a preview appears at the actual recording-relative position and size. Separate-file mode and Record webcam only use a movable, resizable independent preview window. The overlay preview passes mouse input through.
The configured Webcam display ON/OFF shortcut is global. Hiding the preview never removes the webcam from the saved video. Closing an independent preview window hides only that preview. If another program owns the shortcut, assign a different one after the registration notice.
Both preview window types are excluded from screen capture to avoid double compositing. If exclusion fails, the preview stays hidden with an explanation. Preview and recording share one camera input. Hiding an idle preview releases the device; opening Settings also releases it so its preview can use the camera.
Separate-file and webcam-only previews show the complete input, as their recordings do. Crop applies to overlay previews and composite recordings.

**Crop guide in effect selection**
Blur and Mosaic region selection show the Crop bounds as a dashed outline on the complete input image. The outline alternates between DeepSkyBlue for 500 ms and yellow for 500 ms. It is a guide to the visible portion and does not change the effect selection rectangle. Effect regions remain stored in original webcam coordinates.

**Webcam ON/OFF during recording**
Use the webcam icon or its local/global shortcut to toggle webcam content in the saved recording. A webcam initially OFF can be enabled later, with possible input-preparation delay. Overlay OFF removes only the webcam while screen/audio continue. OFF intervals in separate or webcam-only files are black, with audio and duration preserved. Input stays open to allow a quick return. Configure device, position, size, and effects before recording.
The preview display shortcut controls visibility only and does not toggle recorded webcam content.

File: webcam_recording.md
