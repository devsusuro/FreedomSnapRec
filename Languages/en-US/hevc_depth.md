**Precision of color representation**
Bit depth describes how many levels represent colors and brightness. x265, AMD AMF, and NVIDIA NVENC offer 8-bit and verified 10-bit SDR output. AMD AMF supports 10-bit SDR in 4:2:0.

10-bit does not mean HDR. The SDR capture path uses 8-bit input, so 10-bit storage cannot recover missing source information. Playback and editing require support for the selected format.

Enabling the separate experimental HDR10 option uses FP16 HDR capture and Main10 encoding in supported configurations. See the HDR recording help for its limits and unverified behavior.

File: hevc_depth.md
