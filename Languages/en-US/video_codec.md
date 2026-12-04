The video codec determines how recorded screen images are compressed and stored.

*** Summary: H.264 (fastest/lightest) > H.265 > VP9 > AV1 (slowest/heaviest)**
This is a general tendency; results vary with encoder, settings, and hardware.

**== General codecs ==**
H264, HEVC, AV1, and MPEG4 retain the existing recording methods. Quality settings use each encoder's mechanism to adjust image quality and file size.
With Windows automatic selection, choosing AV1 or MPEG4 converts video to that codec after recording. This requires extra time, and re-encoding can change image quality.

**H.264 versus H.265**
H.264 favors playback, editing, compatibility, and speed. HEVC (H.265) favors compression efficiency, storing similar quality in smaller files. H.265 does not always guarantee better image quality; actual results depend on encoder, settings, and video content. The same quality number across different codecs or encoders does not mean equal image quality or file size.

**H.265 licensing**
- Uploading H.265 videos to a platform such as YouTube generally works.
- Hosting the videos yourself: **Licensing risk. Do not use H.265 in this case.**

**For the same reason, this program does not support H.266 recording.**

**VP9**
Google's free codec offers compression efficiency similar to H265(HEVC), but encoding is generally slower and decoding (playback) faster.
Efficiency and encoding/playback speed depend on encoder, decoder, settings, and GPU acceleration, so this comparison does not apply universally. This program currently records VP9 using direct CPU(SW) selection.

**AV1**
A free codec led by organizations including Google, Netflix, Amazon, and Meta.

**AV1 codec: AMD GPU caution**
Some AMD AV1 hardware encoders align resolution to multiples of 64 pixels horizontally and 16 vertically. Otherwise, black padding may appear on the right or bottom. Example: 600×448 becomes 640×448, adding 40 pixels on the right. Even when cropping information is stored, players/editors that ignore it may show padding. This was observed with AMD AV1 hardware and is not a limitation shared by all AV1 encoders. To preserve dimensions, use AV1(SW) or another supported codec. This notice alone does not automatically change the recording area.
(MP4 produced black padding / MKV played stretched.)

AMD documentation (click to open):
https://github.com/GPUOpen-LibrariesAndSDKs/AMF/wiki/AV1-Encoder#av1-specific-api

**MPEG-4**
An option for older-device compatibility; there is little reason to choose this codec today.

**== Lossless codecs (FFV1, Ut Video) ==**
For SDR recording, FFV1 and Ut Video store captured 8-bit RGB values so they can be restored. Avoiding 4:2:0 color reduction and limited-range YUV conversion preserves colored text and sharp edges. Transparency is not stored. This does not guarantee lossless preservation of color conversion performed during capture itself.
FFV1 also supports HDR recording separately. It stores values converted to the selected HDR color format losslessly; supported NVIDIA Vulkan devices also offer FP16 scRGB preservation. This does not mean that color conversion, quantization, or chroma subsampling preserves the original values unchanged. See the HDR recording help for details. Ut Video HDR recording is not supported.
**- FFV1**: Uses compression algorithms, requiring more CPU work and producing smaller files.
**- Ut Video**: Uses less CPU and is faster, but produces larger files. Every frame is stored as a keyframe.
▶ In some players, the playback path and color-conversion settings can make colors look different from the original. A visible color difference alone does not establish that the stored file uses lossy compression.
▶ Color shifts during FFV1 playback were observed with some player/AMD GPU combinations. Compare using another player or different hardware-acceleration settings.

**└ Encoders and file formats**
FFV1 allows direct CPU(SW) or GPU(Vulkan) selection; Ut Video runs on CPU only.
MKV and AVI are supported; files are not automatically saved in another format. AVI uses fixed FPS.

**└ Quality and keyframes**
Quality and QP do not apply to lossless video. Previous quality values remain available when returning to a general codec.
FFV1 CPU supports keyframe settings.
FFV1 Vulkan stores every frame as a keyframe. It uses version 3 for SDR and HDR 4:4:4, and version 4 for HDR 4:2:0 and FP16 scRGB.
Ut Video also stores every frame as a keyframe, so interval controls are disabled while the previous value is retained.

**└ File size and processing speed**
Files can be large and increase CPU, memory, and storage load. **Lossless means preserving the pixel values supplied to the encoder in the selected format; it does not guarantee recording without missed capture frames.** Encoder queues and skipped-frame notices work as before.

**└ Audio and tools**
Lossless applies to video. Audio follows the selected audio codec: MKV supports AAC, Opus, MP3, and PCM; AVI supports AAC, MP3, and PCM. AAC, Opus, and MP3 audio remain lossy even when the video is lossless. The current FFmpeg ffv1, ffv1_vulkan, and utvideo encoders are used. Playback/editing software must also support the codec.

File: video_codec.md
