**1. Windows Graphics Capture (WGC) (recommended, may show a yellow border)**
Captures a screen or window using Windows. Windows may draw a yellow border around the captured monitor. SnapRec has no setting to turn off that border.

**2. Desktop Duplication**
Captures a monitor. WGC missed slightly fewer frames in a comparison, but results depend on the GPU driver and system load. If frames are often missed, try setting Audio compression timing to After recording.

**Cursor issue on some NVIDIA drivers**
Some drivers deliver the cursor as part of the captured desktop. The cursor toggle cannot erase those pixels. Select **Windows Graphics Capture** when the recording must exclude the cursor.

**Recording area**
Rectangular recording captures the area inside the border. Recording an entire monitor includes the taskbar. While recording or paused, you can move the rectangle to another monitor or across multiple monitors. Its size stays fixed.

**Specific window**
Specific-window recording uses WGC and fixes the output size when recording starts. Resizing the window can crop the image or add padding. Minimizing can keep the last frame on screen. Closing the window or losing capture access can stop the recording. If the saved window cannot be restored, SnapRec returns to the existing rectangular area.

**Saving after recording**
In Windows automatic selection, the H.264 or HEVC video track is copied when the keyframe interval is Automatic (0). A positive H.264 or HEVC interval, or selecting AV1 or MPEG-4, uses CPU conversion after recording.

If saving fails, check the recovery source path shown in the error message.


File: capture_method.md
