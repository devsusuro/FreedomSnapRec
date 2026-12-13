**Example test results for the Automatic (0) keyframe interval**: Keyframes were set approximately every 5 seconds with no screen motion and approximately every 1 second with frequent motion. Results may vary with codec, encoder, and recording conditions.

**With variable FPS, 1 second and 60 frames are not guaranteed to correspond.**

**What is a keyframe?**
A reference frame that can be reconstructed without depending on other frames' video information. Keyframes affect seeking and editing. Shorter intervals can increase file size at similar quality. This setting does not fix frames missed during capture.

**Seconds**
1 requests a keyframe approximately every second of video time; 2 requests one approximately every two seconds. Even with variable FPS, requests use actual video timestamps rather than a simple frame-count conversion. If no frame exists at the target time, the first available frame after that time is designated as a keyframe. No missing frames are created. The encoder may insert additional keyframes.

**Frames**
60 requests a keyframe every 60 actually recorded frames. This is approximately one second at fixed 60 fps. With variable frame rate, for example, recording at 60 fps does not guarantee that a 60-frame keyframe interval equals one second.

**0 (Automatic)**
In either unit, zero uses the encoder's automatic setting. It does not always mean two or five seconds. Check the actual interval in the resulting file. Switching units on screen converts the number using the currently configured FPS. Examples: 1 second ↔ 60 frames at 60 fps; 1 second ↔ 90 frames at 90 fps. Zero (automatic) remains unchanged. Switching to Frames rounds fractional values to the nearest whole frame. Seconds allows input down to 0.001 second.

YouTube recommends a 2-second keyframe interval for live streaming: https://support.google.com/youtube/answer/2853702

**Recording method and when settings apply**
“Encoder selection mode _ Windows automatic selection” applies positive intervals through CPU re-encoding after recording. Direct CPU/AMD/NVIDIA/Intel selection applies them during recording. Direct selection does not automatically switch to an unsupported GPU.

**HEVC - CPU(SW) - Kvazaar encoder limitation**
x265 can force keyframes by time even with variable FPS, but the current Kvazaar encoder cannot use Seconds in this configuration. Selecting this combination therefore displays a notice, automatically switches to Frames, and converts the number using the configured FPS.
Fixed FPS or zero (automatic) retains Seconds. Turning fixed FPS off or changing the interval to a positive value triggers the same adjustment if it creates the restricted combination. With fixed FPS, a constant frame interval equal to seconds × FPS can be used.

**Quality and saving time**
When automatic selection requires re-encoding after recording, additional quality loss and longer saving time may result. For H264/HEVC, selecting interval zero avoids re-encoding. Automatic AV1/MPEG4 continues to convert after recording as before.

**Saving indication**
The recording-area border uses the theme’s saving color during finalization.

**Unit selection buttons**
Adjustment amounts can be changed under Settings → Other settings.
Switching units converts the value using the currently configured FPS. Seconds to frames rounds to a whole frame; frames to seconds rounds to three decimal places. Positive values remain at least one frame or 0.001 second. Values above the input maximum are clamped to the maximum with a notice. With variable FPS, this is a convenience conversion and does not guarantee identical keyframe timing. Changing the display language alone does not convert the value.

**FFV1 GPU(Vulkan)**
Vulkan is a common specification across the three GPU manufacturers (NVIDIA, AMD, Intel).
Vulkan recording stores every frame as a keyframe. Selecting Vulkan disables the interval control and preserves its value. Returning to CPU SDR makes the value available again.

This file is UTF-8 Markdown (.md). After editing, reopen '?' to reload it with line breaks preserved.

File: keyframe.md
