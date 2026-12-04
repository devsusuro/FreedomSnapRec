**Video standards**
       ┌─► HLG (live broadcasts and camera capture / no HDR metadata)
SDR ────┤
       └─► HDR10 (movies, streaming and games / static metadata) ─► HDR10+ (dynamic metadata)

**• SDR** (baseline): The conventional standard for brightness and color range. It provides a reference point for understanding HDR formats.
**• HLG and HDR10** (two baseline HDR formats): Both use 10-bit color depth and the wide BT.2020 color gamut. They serve different uses.
 **• HLG**: Suited to live broadcasting and camera capture when adding HDR metadata is impractical and compatibility with older SDR TVs matters.
 **• HDR10**: Suited to movies, streaming services such as Netflix, and console games. Static metadata can describe brightness for the content as a whole and can be set during production.
**• HDR10+** (an extension of HDR10): Adds dynamic metadata so the display can adapt brightness and contrast from scene to scene or frame to frame, helping preserve detail in both dark and bright scenes.

**HDR10 recording (experimental)**
Actual HDR desktop capture and display have not been verified on an HDR monitor. Synthetic HDR conversion, CPU x265 and AMD/NVIDIA GPU encoding and overlay compositing have passed internal checks. Actual screen capture remains unverified: initialization failed in the diagnostic execution environment, including the existing SDR capture path. Internal checks do not replace HDR-monitor validation.

**Supported HLG and HDR10+ combinations (experimental)**

- **H.265 (HEVC) → x265, AMD AMF, or NVIDIA NVENC → MP4 or MKV**. HDR10+ also supports 0–3 B-frames with x265 or NVIDIA. AMD uses zero B-frames. All three metadata processing timings are supported.
- **H.264 → x264 or NVIDIA NVENC → MP4 or MKV for HLG, MKV for HDR10+**. Fixed QP 0 uses High 4:4:4 Predictive, retaining the selected HDR chroma format on x264 and using 4:4:4 on NVIDIA.
- **AV1 → SVT-AV1, libaom-av1, rav1e, AMD AMF, or NVIDIA NVENC → MP4, MKV, or WebM**
- **VP9 → libvpx-vp9 → MP4, MKV, or WebM for HLG, MKV or WebM for HDR10+**
- **FFV1 → CPU or NVIDIA Vulkan → MKV**. Set the HDR color format to 4:2:0.

In Encoder Advanced Options, enable HDR recording and choose an HDR format. For HLG recording, select HLG. For HDR10+ recording, select HDR10, then enable HDR10+ output.

HDR10+ metadata timing is available for supported H.264, HEVC, AV1, VP9, and FFV1 combinations. Change it in Settings → Recording below Audio compression timing, or in Encoder Advanced Options.

H.264 and FFV1 store HDR10+ dynamic metadata in the MKV container. FFmpeg was able to read it, and HDR10+ display can vary by player and display. Capture and playback on an actual HDR monitor, long recordings, and 4K recording performance have yet to be verified.

**H.264 HDR (experimental)**
Direct x264 and NVIDIA NVENC encoders with High 10 support can save MP4 or MKV. WGC and Desktop Duplication support region or full-monitor recording. Output uses 10-bit color with fixed QP or supported QP ranges and a constant frame rate. Ordinary QP supports 0–3 B-frames; fixed QP zero uses zero B-frames with x264 or 0–3 with NVIDIA. QP 0 uses High 4:4:4 Predictive retaining the selected HDR chroma format on x264 or using 4:4:4 on supported NVIDIA encoders. x264 writes mastering metadata to the bitstream, while the tested NVIDIA path stores it in the container. Actual HDR-monitor capture and playback remain unverified.

**Supported configurations**
Direct H265 recording supports x265, AMD AMF, or NVIDIA NVENC in MP4 or MKV. A region or full display with Windows HDR enabled can use WGC or Desktop Duplication. Experimental window recording uses WGC and can include the window frame or capture only the client area. The output keeps its initial dimensions if the window is resized. Turning HDR off, disconnecting or changing the display mode, or moving the target window to a different monitor reports an error. Protected content may be blocked. Actual HDR window capture has yet to be verified.

**Video settings**
Records in the selected HDR chroma format / its matching profile / 10-bit with fixed QP or a QP range. x265 and NVIDIA allow up to three B-frames, and AMD records with zero B-frames. FPS, QP, encoding speed, and explicit keyframe intervals apply. Video uses constant-rate timestamps. Missed deadlines repeat the preceding frame, so real-time 4K performance is not guaranteed.

**Webcam, text, drawing and mouse effects**
Uses existing position, size, transparency, crop, blur and mosaic settings. SDR overlay colors are converted to linear scRGB before compositing; the desktop itself is never converted to 8-bit. Webcam input is treated as SDR.
Overlay white follows the monitor's SDR white level reported by Windows. If initially unavailable, a fallback value is used. A previously read value is retained on a temporary query failure. This does not tone-map or change the brightness of the HDR desktop itself.
Both WGC and DesktopDuplication use the separate HDR cursor compositor, supporting size adjustment and ON/OFF during recording. Monochrome invert cursors invert against the reference white. Webcam, text and drawing also support live ON/OFF and clearing. Display visibility and recording inclusion remain separate controls.

**Brightness metadata and verification limits**
Static metadata uses a BT.2020/D65 template with 1000-nit maximum and 0.0001-nit minimum; these are not measured monitor values. MaxCLL/MaxFALL are unknown; the encoder either records zero or omits that metadata.
Physical HDR-monitor/webcam verification, visual checks across custom cursor types, long recordings and 4K performance remain unverified.

**VP9 HDR (experimental)**
Enable HDR in VP9 encoder advanced options. Direct CPU encoding (libvpx-vp9) supports MP4, MKV and WebM. Capture can target a region, monitor, specific window, or a supported DX11/DX12 game window. Region and monitor recording require Windows HDR on the capture monitor.

**Output format**
Records 10-bit BT.2020. HDR10 and HDR10+ use PQ. HLG uses the HLG transfer characteristic. 4:2:0 uses Profile 2, and 4:2:2/4:4:4 use Profile 3. Frames may repeat to keep a constant frame rate when processing falls behind.

**Luminance metadata**
The container stores mastering information for HDR10 and HDR10+. The test template uses BT.2020/D65, a maximum of 1000 nits and a minimum of 0.0001 nit. HLG does not use this static mastering information.

**Overlays and validation**
The common HDR compositor handles webcam crop/blur/mosaic/position/size, text, drawing, cursor and mouse effects. Only SDR overlay layers are converted to linear light for blending; the HDR screen is not reduced to 8-bit SDR. Display visibility and recording inclusion retain their separate existing behavior. Audio, pause and live overlay inclusion use the common recording session.

**Not verified on an actual HDR monitor.**
Synthetic HDR color/luminance/metadata, production recording sessions and file decoding are internally checked. Actual HDR desktop capture/playback, visual color/luminance, device disconnection, long-duration capture and real-time 4K throughput remain unverified. The current non-HDR monitor cannot verify those aspects. This is CPU encoding, not GPU encoding.

**MP4 internal compatibility**
MP4 is also supported. VP9 is copied from the intermediate MKV without re-encoding, preserving 10-bit BT.2020 and the selected transfer characteristic (PQ or HLG). File structure, seek and software decoding are checked; this does not guarantee correct HDR display in every player. VP9 Profile 2 and HDR output support depend on the player, GPU and operating system. Actual HDR monitor capture and visual verification remain unverified.

**Checks without an HDR monitor**
Two software decoders produced identical video results for MP4, MKV and WebM. On the current PC, 24 D3D11VA hardware-decoded frames also matched the software reference. This checks GPU decoding; it does not verify HDR monitor output or actual HDR desktop capture.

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

**Preserving the HEVC HDR preference**
Changing from x265 to Kvazaar retains the saved HDR choice. In Kvazaar the checkbox remains checked but disabled, while actual capture/conversion/recording uses SDR. Switching back to x265 restores the HDR choice. A retained check is a preference, not active HDR on an unsupported encoder.

**FFV1 HDR (experimental)**
Capture a region or monitor through WGC or Desktop Duplication on a single display with Windows HDR enabled, and save to MKV. CPU and supported Vulkan devices offer 10-bit 4:2:0 and 4:4:4. RGB 10-bit (PQ) is available with CPU encoding. NVIDIA Vulkan devices that pass the capability check can preserve FP16 scRGB values, bypassing PQ conversion and 10-bit quantization. With effects enabled, the composited values are stored. Capture and color display on a physical HDR monitor remain unverified.

**Window and DirectX game HDR recording (experimental)**
- Specific-window recording uses WGC, with or without the window frame. Game-window HDR recording uses DX11 or DX12. Both targets support the H.264, HEVC, AV1, VP9 and FFV1 combinations listed above. HLG and HDR10+ depend on the selected combination.
- Recording requires confirmation of the game's color-space assignment. If attaching to a game already in HDR fails, reapply its HDR/display setting and retry recording. Unconfirmed input is not silently replaced with SDR.
- HLG output converts confirmed scRGB/PQ input while recording. It does not automatically identify whether the original content used HLG.
- HDR10+ metadata is generated by analyzing the captured frames. Supported combinations offer all three processing times, including analysis or insertion during recording. This does not preserve a game's original HDR10+ metadata.
- Drawing, webcam, text, FPS, audio, pause and display transitions were checked internally with synthetic DX11/DX12 windows. Actual games, HDR-monitor display and physical devices require separate validation.

**Internal HLG input path (experimental)**
Receiving, color conversion, composition and saving were checked internally with explicitly identified 10-bit P010 synthetic HLG input. The internal path supports NVIDIA/AMD GPU conversion and HLG or HDR10 output to MP4/MKV through the x265, AMD and NVIDIA HEVC encoders.

This does not add automatic detection or attachment to an actual game's HLG output. Game capture continues to use the scRGB/PQ inputs described above. Actual HLG games and HDR-monitor display remain unverified. Preserving a game's original HDR10+ metadata is not included.

## HDR chroma format

Choose a supported chroma format in Advanced encoder options. HDR and SDR chroma preferences are stored separately.

- H.264 — x264 and supported NVIDIA GPUs: 4:2:0, 4:2:2, 4:4:4
- H.265 — x265 and supported NVIDIA GPUs: 4:2:0, 4:2:2, 4:4:4
- AV1 — libaom-av1 and rav1e: 4:2:0, 4:2:2, 4:4:4
- VP9 — 4:2:0, 4:2:2, 4:4:4
- AMD H.265/AV1, NVIDIA AV1 and SVT-AV1 remain 4:2:0.

These choices apply to PQ, HLG and HDR10+ output supported by the selected combination. 4:2:2 and 4:4:4 retain finer color boundaries but may increase file size and processing cost. Player and hardware decoder support varies. Use 4:2:0 when broad HDR10 device playback compatibility matters. Color reproduction on a physical HDR monitor remains unverified.

The profile follows the chosen chroma format automatically. NVIDIA H.264 fixed QP 0 uses 4:4:4 while preserving the normal HDR chroma preference.

File: hdr_recording.md
