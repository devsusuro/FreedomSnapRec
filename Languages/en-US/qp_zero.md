## About QP 0
Fixed QP 0 is a special setting that asks a supported encoder to use QP 0.

Whether QP 0 is lossless depends on the encoder and its settings. To preserve pixel values exactly after decoding, choose the Lossless option on a supported configuration.

The combinations below apply when you select the encoder directly for screen recording. For GPU encoding, your device and driver must support the selected format.

**Combinations that support fixed QP 0**
In Fixed mode, move the QP slider all the way to the left to select 0. Move it to 1 or higher to return to a standard QP. Quality 100 maps to QP 1.

- **H.264 SDR** — x264 (8-bit and 10-bit), AMD (8-bit 4:2:0), and NVIDIA (8-bit). With x264 and NVIDIA, you can choose among the supported 4:2:0, 4:2:2, and 4:4:4 formats.
- **HEVC SDR** — x265 and NVIDIA (8-bit and 10-bit 4:2:0, 4:2:2, and 4:4:4), AMD (8-bit and 10-bit 4:2:0), and Kvazaar (8-bit 4:2:0).
- **10-bit HDR10, HLG, and HDR10+** — H.264 with x264 or NVIDIA, and HEVC with x265, AMD, or NVIDIA. HEVC with x265 or NVIDIA also supports B-frames in HDR10+. Select MKV for H.264 HDR10+.

**What changes when you select fixed QP 0**

- **H.264 SDR with x264** — The profile switches to High 4:4:4 Predictive. The selected chroma format and bit depth stay the same. The B-frame count is set to 0.
- **H.264 HDR with x264 or NVIDIA** — Both encoders use High 4:4:4 Predictive. x264 uses zero B-frames; NVIDIA supports 0–3 B-frames. x264 retains the selected HDR chroma format, while NVIDIA switches to 4:4:4. Both preserve the 10-bit pixels passed to the encoder losslessly. Selecting QP 1 or higher restores the normal HDR chroma preference and its matching profile.
- **H.264 SDR with AMD or NVIDIA, and HEVC SDR or HDR with x265 or NVIDIA** — You can select B-frame counts that passed testing in Encoder Advanced Options. HEVC HDR retains the selected HDR chroma format and 10-bit depth. HEVC with AMD or Kvazaar uses zero B-frames.

**Combinations that support a minimum QP of 0 in Range mode**
Turn on ‘Set minimum and maximum manually’, enter 0 as the minimum, and set the maximum to at least 1. The encoder chooses a QP within that range, so the value can vary from frame to frame.

- **H.264 SDR** — x264 (8-bit and 10-bit) and NVIDIA (8-bit).
- **HEVC SDR** — x265 and NVIDIA (8-bit and 10-bit).
- **10-bit HDR** — H.264 with x264, HEVC with NVIDIA or x265 (HLG and HDR10+), and AV1 with libaom-av1 (with ‘Low latency’ turned off).

Setting the range minimum to 0 keeps the profile, chroma format, and B-frame settings used in Range mode. For example, H.264 HDR with x264 retains the selected HDR chroma format and its matching profile.

**The Lossless option and QP 0**
Whether QP 0 is lossless depends on the encoder and settings. Lossless encoding preserves the pixels passed to the encoder after color conversion.

For HDR10, HLG, or HDR10+ recording with VP9 (libvpx-vp9) or AV1 (libaom-av1 or SVT-AV1), select Lossless in the main window to record at qindex 0. This turns off lookahead in libaom-av1 and makes every SVT-AV1 frame a keyframe.

* File: qp_zero.md
