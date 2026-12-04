**Requests Windows hardware encoding for H.264/HEVC recording.**

**When checked**
Requests Windows Media Foundation to choose an available hardware encoder. This automatic method does not directly select AMD AMF(VCE/VCN), NVIDIA NVENC, or Intel QSV. To select one explicitly, use direct encoder selection. The program does not identify and display the selected encoder or verify GPU use, so checking this option is not proof that the GPU is being used.

**AV1 + Windows automatic selection + Request HW encoding**
Recording initially uses H.264, and the hardware encoding request applies to that stage. After recording, the CPU converts video to AV1. To record AV1 directly with a GPU, select an AV1-capable AMD/NVIDIA/Intel hardware encoder under direct encoder selection.

**When unchecked**
Configures a software encoding path. Available software encoders depend on the codec and Windows environment.

**Unsupported configurations**
Recording may fail to start if the GPU, driver, codec, resolution, and FPS combination is unsupported. The current design does not guarantee automatic CPU fallback after hardware failure. Try unchecking this option, selecting H.264, or reducing resolution/FPS to identify the cause.

**Scope**
This option applies to H.264/HEVC during recording. AV1/MPEG-4 conversion after recording and re-encoding caused by a positive keyframe interval use the CPU and are not affected by this checkbox. It does not apply to audio-only recording.

CPU manufacturer and GPU are different things.
Having an AMD CPU does not imply that an AMD video encoder is used. An integrated or discrete GPU must support encoding the codec. Codec decoding support and encoding support are also different.

**Direct encoder selection**
The post-recording video conversion described above concerns Windows automatic selection (the existing method).
See the “?” help beside Direct encoder selection for details.

File: hardware_encoding.md
