**AV1 HDR (experimental): including stage 4 overlay integration validation**
Supported with Direct encoder selection → CPU(SW) → SVT-AV1/rav1e/libaom-av1 or AMD AMF/NVIDIA NVENC. Intel HDR is unsupported. No automatic encoder fallback occurs.

**Scope and resolution restrictions**
Supports MP4, MKV and WebM for regions, monitors, specific windows, and supported DX11/DX12 game windows. Region and monitor recording require Windows HDR on the capture monitor.
CPU and NVIDIA encoders require both dimensions to be at least 64 pixels after even-size padding. AMD requires at least 256×128, width divisible by 64 and height divisible by 16. Other sizes were enlarged by internal alignment on the tested AMD driver, so they are rejected without silently resizing the recording. For example, 1920×1080 cannot use AMD HDR: explicitly adjust the area to 1920×1088 or choose SVT-AV1. These restrictions do not affect existing SDR recording.

**Effective format and encoding settings**
Records in the selected 10-bit BT.2020 chroma format. HDR10 and HDR10+ use PQ. HLG uses the HLG transfer characteristic. Profiles are Main for 4:2:0, Professional for 4:2:2 and High for 4:4:4. SDR chroma/depth preferences are preserved and restored when HDR is OFF. Each CPU encoder retains its speed/tuning/tiles; AMD uses encoding speed/efficiency, usage and async depth. AMD HDR disables preanalysis. NVIDIA uses the speed/efficiency preset and supports 0–3 B-frames in HDR as well. Quality and keyframe settings apply. A constant-FPS timeline may repeat frames when processing falls behind.

**HDR metadata**
For HDR10 and HDR10+, all encoders write native AV1 10-bit/PQ/BT.2020 color signaling and mastering metadata in the MP4/MKV/WebM container. SVT-AV1/AMD/NVIDIA additionally write native AV1 mastering metadata OBUs. The current FFmpeg rav1e/libaom integration does not emit those OBUs: extracting raw .obu without its container loses mastering metadata, while native 10-bit/PQ/BT.2020 signaling and image pixels remain intact. Values use the BT.2020/D65, 1000/.0001 nit experimental template, not measured display or content-peak values. Unknown MaxCLL/FALL are omitted. Rounding to AV1 specification units can cause small differences from container values. HLG signals its own transfer characteristic and omits this static mastering information.
The tested AMD output wrote HEVC-scaled coordinates/luminance in AV1 metadata. Saving corrects only recognized metadata values to AV1 units without video recompression. Unrecognized layouts/values fail explicitly instead of being overwritten blindly.

**Validation scope**
Synthetic HDR input was encoded on the actual AMD Radeon 760M in this PC. Checks cover MP4/MKV/WebM, 10-bit/PQ/BT.2020, mastering metadata, exact output dimensions, decode/seek, audio and pause timing. Tests on the NVIDIA RTX 5060 Ti also covered HDR signaling, compositing, audio, pause, decode and seek in all three containers. Advanced-option Apply also uses synthetic input.
Actual HDR monitor capture/display, visual color/luminance, other webcams/physical disconnection, long recordings, real-time 4K and other AMD GPUs/drivers remain unverified. Synthetic WGC/DD-configured sessions do not establish actual capture-API success. Composition runs on the CPU or GPU depending on the recording path. HDR color conversion can run on the selected GPU. Auto mode falls back to the CPU if GPU conversion fails. Internal SVT-AV1/AMD overlay integration validation was completed in stage 4.

**Stage 4: combined effects and live changes**
Webcam, text, drawing, cursor, highlight and left/right/middle click effects share the HDR compositor. Display-only preview flags remain separate from recording inclusion.
Passed 24 recording cases (SVT-AV1/AMD × MP4/MKV/WebM × audio compression timing × 50%/150% webcam size) and two per-encoder isolated-layer/drawing undo-redo cases. Checks cover 80/203-nit reference white, effect updates over a static source, live ON/OFF/clear without ghosts, pause/audio timing, encoded HDR metadata, seeking and decoding. These cases use synthetic HDR screen/camera/audio inputs.
A separate 23-case physical-camera supplement verified icspring camera acquisition, HDR composition, separate saving, OFF/ON and recovery after interrupting its test-owned capture process. No physical USB unplug was performed. This does not establish actual HDR monitor capture/display success or compatibility with all devices.

**Additional rav1e/libaom-av1 support**
Each CPU encoder passed 21 HDR encoding/session/apply checks, plus 26 combined overlay checks across both encoders. Live effects ON/OFF, clear/undo/redo, pause and audio synchronization were checked with synthetic inputs; this is not actual HDR monitor capture/display validation.
rav1e can require additional saving time after recording stops. The existing libaom-av1 seek/playback warning remains: adding HDR does not establish that the player issue is fixed. No automatic fallback to another encoder is used.

**Final internal checks and processing throughput**
Additional SVT-AV1/AMD/rav1e/libaom cases covered combined effects, audio/pause, seeking near the beginning/middle/end and two independent decoders. Actual HDR monitor capture/display was excluded.
An earlier synthetic benchmark using CPU color conversion measured about 4–6 fps at 1280×720 and 2–3 fps at 1920×1088, including composition, conversion, encoding and finalization. These measurements apply to the CPU conversion path. See the HDR color conversion help for the separate GPU conversion benchmark.

See hdr_recording.md for supported HDR chroma formats and encoder combinations.

File: av1_hdr.md
