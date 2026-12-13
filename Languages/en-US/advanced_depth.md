**Precision of color representation**
Bit depth describes how many levels represent colors and brightness. 10-bit provides more levels than 8-bit.

x264 and supported NVIDIA NVENC encoders offer 10-bit SDR after verifying 10-bit output.

10-bit 4:2:0 uses High 10, 10-bit 4:2:2 uses High 4:2:2, and 10-bit 4:4:4 uses High 4:4:4 Predictive. Apply and recording initialization verify the output profile, chroma format, and bit depth.

10-bit does not mean HDR. Capture input is currently 8-bit SDR, so saving it as 10-bit does not recover missing source color information. Playback and editing also require H264 10-bit support.

File: advanced_depth.md
