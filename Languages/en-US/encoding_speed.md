**Encoding speed / compression efficiency**
Selects the effort spent on compression, separately from quality/QP. Slower settings may improve compression, but effects depend on GPU, codec, content and rate control. They do not guarantee smaller files or better quality. Insufficient throughput can cause dropped frames or longer finalization.

## Speed options by software encoder
- **H.264 (x264) and H.265 (x265)** use named presets. Faster presets can reduce CPU load during recording.
- **H.265 (Kvazaar)** uses library settings when Default is selected. A named preset can also be selected.
- **AV1 (SVT-AV1)** offers presets 0–11 in this program. Higher numbers prioritize speed. Selecting a number also applies it to post-recording AV1 conversion under Windows automatic selection.
- **AV1 (libaom-av1 and rav1e)** use cpu-used or speed in Advanced options.
- **VP9** has a separate encoding-speed help page.

**GPU encoding speed**
- Speed priority: AMD speed / NVIDIA P2 / Intel veryfast
- Balanced: AMD balanced / NVIDIA P4 / Intel medium
- Compression priority: AMD quality / NVIDIA P6 / Intel slow
- NVIDIA offers P1 through P7. P1 prioritizes encoding speed and P7 prioritizes compression efficiency. P2, P4 and P6 keep their Speed priority, Balanced and Compression priority labels.
These group similar intentions, not equivalent speed/quality/size across vendors. There is no legacy/default choice. Saved independently for each H264/HEVC/AV1 and GPU-vendor combination. Quality/QP, profile and B-frame settings remain in effect.
Windows automatic mode does not use these direct GPU choices.
AMD initialization and encoding were tested. For NVIDIA, standard H.264, HEVC and AV1 encoding was tested at P1 through P7 on the RTX 5060 Ti. Intel option routing was verified, with actual support checked on the target PC when applying settings or starting a recording.

Equal numbers on different encoders do not imply equal speed or quality.

File: encoding_speed.md
