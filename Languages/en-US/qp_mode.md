**Quality and QP**
A lower QP generally improves image quality. Very low values can make files much larger for little visible improvement. The effect varies by video.

The Quality and QP sliders are linked.

**Lossless option**
Lossless compression can produce much larger files. The decoder reconstructs the YUV frames supplied to the encoder exactly. Use FFV1 or Ut Video to preserve RGB screen capture values.

**Encoders that support the Lossless option**
- H.264: (SW) x264 / (GPU) NVIDIA NVENC (8-bit 4:2:0, 8-bit or 10-bit 4:4:4)
- H.265: (SW) x265 / (GPU) NVIDIA NVENC
- AV1: (SW) libaom-av1 / SVT-AV1
  (In 10-bit lossless mode, SVT-AV1 saves every frame as a keyframe. In tests where inter-frame encoding changed some pixel values, this preserved the encoder input exactly.)

## [How it works]
**Quality and sliders**
Quality accepts 0–100. For H.264 and HEVC, QP is round(51 − quality × 0.5), with halves rounded up. The regular QP range is 1–51. Supported combinations also allow fixed QP 0. Typed odd values are preserved. Existing restrictions apply during recording, for invalid input, and in lossless and audio-only modes.

**Direct AMD H264**
Range mode uses vbr_peak and qmin/qmax with QP−4 (at least 1) as the minimum and QP+4 (at most 51) as the maximum. The bitrate and buffer policy is the same as AMD HEVC below. VBAQ, preanalysis and frame skipping are disabled. Fixed mode retains cqp.
If the AMD QP range check fails, the same AMD encoder is retried with fixed QP. Only a successful fixed check permits fallback. If both fail, recording is blocked; it does not switch to CPU. Range-disable records are separate for H264 and HEVC and are retried after restart.

**Direct AMD HEVC**
Range mode uses AMF vbr_peak with I/P minimum and maximum QP. Target bitrate is width×height×FPS×(0.03+quality×0.002), clamped to250,000..100,000,000bps. Peak bitrate is2×target and buffer is4×target. These are rate-control targets, not output bitrate or size guarantees. VBAQ, preanalysis and frame skipping are disabled.
Fixed mode retains cqp and the existing I/P QP values. Quality and size can differ between modes. Frame QP limits and internal block processing are distinct, and results depend on GPU, driver and content.
If range initialization fails but fixed initialization of the same encoder succeeds, range is disabled for this FFmpeg for the current process. The UI shows Fixed QP, recording uses fixed QP, and the saved preference is preserved. A tooltip/recording message explains the reason. If both fail, recording is blocked with an error. Restarting retries range support.

**Other combinations**
See QP control mode help for the supported direct SDR combinations. Range mode uses VBR on NVIDIA NVENC and CRF with QP limits on x264 and x265. The mode button is disabled for unsupported combinations. Your selection is restored when you return to a supported combination.

**Post-conversion and saving indication**
With Windows automatic encoder selection, HEVC with a positive keyframe interval may require a fixed-QP CPU conversion and therefore shows Fixed QP for that conversion. Direct GPU displays describe the selected GPU encoder.
The recording-area border uses the theme’s saving color during finalization.

* File: qp_mode.md
