## QP control mode
Choose how the minimum and maximum QP values are passed to the encoder.

The lossless and quality controls at the top start with the main window's settings. Select OK to apply your changes.

**Fixed QP and QP range**
For H.264 and HEVC, range mode uses QP−4 (at least 1) as the minimum and QP+4 (at most 51) as the maximum. AV1, VP9, and MPEG-4 translate the same quality interval to each encoder's scale.

*** Fixed QP (recommended)** keeps compression strength consistent. **Bitrate tends to rise in complex scenes and fall in simple scenes.** File size and perceived quality can still vary.

*** QP range** sets a minimum QP to limit how much quality and file size can increase and a maximum QP to limit compression loss. In complex scenes, compression loss can increase as QP approaches the maximum. File size can still vary without a guaranteed cap.

**Set minimum and maximum manually**
The calculated range is displayed when the checkbox is off. Turn it on to set the limits for the selected encoder. This disables the QP slider. In SDR, a minimum of 0 is available for 8-bit and 10-bit x264, x265, and NVIDIA HEVC, and for 8-bit NVIDIA H.264. These combinations support 4:2:0, 4:2:2, and 4:4:4. The maximum must be at least 1.

**Direct SDR recording combinations with range mode**
- H.264 — x264, AMD AMF, NVIDIA NVENC
- HEVC — x265, AMD AMF, NVIDIA NVENC
- AV1 — NVIDIA NVENC, libaom-av1, SVT-AV1
- VP9 — libvpx-vp9
- MPEG-4 — FFmpeg software encoder

**Direct HDR recording combinations with range mode**
- H.264 — x264 supports a minimum of 0.
- HEVC — x265, AMD AMF, and NVIDIA NVENC. A minimum of 0 is available with NVIDIA and with x265 in HLG or HDR10+.
- VP9 — libvpx-vp9. The minimum is 1.
- AV1 — libaom-av1, SVT-AV1. libaom-av1 supports a minimum of 0 with low latency turned off.

* File: qp_control_mode.md
