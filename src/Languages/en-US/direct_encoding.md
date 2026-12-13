Direct selection uses the chosen CPU or GPU encoder to compress video during recording.

**Encoder types**
* CPU encoders include x264 and Windows SW for H.264, x265 and Kvazaar for HEVC, SVT-AV1, libaom-av1 and rav1e for AV1, libvpx-vp9 for VP9, plus the FFmpeg MPEG-4, ffv1 and utvideo encoders. CPU load varies with resolution and FPS.
* AMD (GPU) : h264_amf / hevc_amf / av1_amf
* NVIDIA (GPU) : h264_nvenc / hevc_nvenc / av1_nvenc
* Intel (GPU) : h264_qsv / hevc_qsv / av1_qsv

Select a GPU by model to use that device for capability checks and recording.

The legacy MPEG-4 codec supports CPU only.
AVI supports H264, MPEG-4, FFV1, and Ut Video. Even if a GPU is present, older GPUs may not support HEVC or AV1 encoding.

**Screen capture**
Normal recording captures SDR BGRA at 8 bits. Experimental HDR uses a separate FP16 capture path with supported H.264, HEVC, VP9, AV1 and FFV1 configurations. See each codec’s HDR help for details.
With fixed FPS disabled, unchanged captured images may be omitted while preserving timestamps. Fixed FPS or AVI repeats the last image as needed to match the specified FPS, so duplicate frames may occur. The specified FPS is a capture ceiling; insufficient encoding throughput or screen updates can reduce the number of unique frames.
The buffer between capture and encoding is limited. If processing delays cause frames to be skipped, the skipped count is reported when saving finishes. High-resolution CPU HEVC/AV1 may require lower FPS or a GPU encoder.

**NVIDIA GPU-memory path**
Supported NVIDIA 4:2:0 recordings with ordinary fixed QP keep capture, composition, color conversion and encoding on the same GPU. H.264 SDR supports 0–3 B-frames and automatic keyframes (0). HEVC and AV1 SDR require zero B-frames and a positive keyframe interval. HDR also supports specific windows and automatic keyframes with zero B-frames. For HDR10+, select After recording for metadata processing. Lossless, QP zero, range QP and game-window capture use the existing path.
This still does not guarantee the requested number of unique frames. The encoding queue setting applies to the existing delivery path.

**Keyframes and quality**
Direct selection applies keyframe interval and quality during recording. Zero uses the encoder's automatic setting. Positive values follow the selected seconds/frames unit. Seconds request keyframes based on actual video time; frames use the recorded frame count. See the keyframe help for the CPU HEVC variable-FPS + seconds limitation.
Quality from 0 to 100 is mapped to the chosen encoder’s quality control. Normal saving copies the encoded video track.

**Audio and pause**
Audio is captured through WASAPI. Audio compression timing controls whether AAC, MP3 or Opus is encoded during recording or retained as WAV and encoded after recording before being combined with video. PCM is saved uncompressed in supported formats. Paused time is excluded from audio and video. Audio-only recording uses a separate path.
REC and pause are disabled while saving. On failure, .video.source.mkv and audio sources may be retained for recovery. Do not force the program to close before saving completes.

**Skipped-frame notice**
“Frames skipped due to encoding delivery delays,” shown after recording, counts frames skipped because the encoder input queue was full. This applies to the existing delivery path for CPU, AMD, NVIDIA and Intel direct encoders. The GPU-memory path does not use this queue.
Frames missed during capture or gaps caused by processing delays are not included. Missing frames or stutter may therefore occur even without this message. A larger queue can absorb brief delays but cannot fix a sustained throughput shortage.

 * Adjust this under Settings → Recording → Encoding queue.

**Saving indication**
The recording-area border uses the theme’s saving color during finalization.

**[Details] Encoder preflight and recording startup speed**
With direct selection, the current settings are checked at program startup. After relevant settings change and briefly stabilize, another check runs in the background. A new result is used when actual test options change, including encoder, codec, resolution, FPS, quality, keyframes or video format. Moving the area without resizing it or changing audio settings reuses the same video check result.
If the same settings have already been checked, starting recording does not repeat the test encoding. If a check is in progress, recording waits for it; if no result is available, a check runs before recording. Results are retained only during the program session. Restarting the program or changing FFmpeg triggers new checks. Settings outside the recent-result cache may also need rechecking.
A background check failure does not show a popup on every setting change; it is reported when recording is requested with those settings. Actual recording initialization failures are also reported without automatically changing encoders.
This does not apply to Windows automatic selection or audio-only recording. Launching FFmpeg for actual recording and initializing screen/audio capture still occur when recording starts, so some preparation time remains.

**[Details] FFV1 GPU(Vulkan)**
Vulkan is a common specification across NVIDIA, AMD, and Intel GPUs.
Recording starts after initialization and a test encode pass on the selected Vulkan device. A failure is reported and the device selection is retained.
Vulkan encoding can be slower than CPU encoding. MPEG-4 and Ut Video direct encoding are CPU-only.

**[Details] VP9 CPU(SW)**
VP9 uses the libvpx-vp9 CPU encoder and supports MP4, MKV and WebM. SDR uses 8-bit 4:2:0 and HDR uses 10-bit 4:2:0. Quality maps to CRF.

File: direct_encoding.md
