**x265**
A CPU H.265 encoder (libx265) that supports fixed QP and QP ranges. Advanced options offer supported B-frame counts, encoding speed, chroma formats and bit depths. High resolution and FPS can increase CPU load.

**Kvazaar**
The existing CPU software encoder (libkvazaar). Its current path remains 4:2:0, 8-bit, with zero B-frames. Saved x265 chroma-format and bit-depth preferences are retained when switching settings.
An encoding-speed preset is available in Advanced options.

**When used**
Applies to direct CPU(SW) H265 recording. Windows automatic selection also uses this software encoder when a specified keyframe interval requires conversion after recording, retaining the existing 4:2:0, 8-bit output. This selection is unused and disabled for direct GPU recording or automatic selection without conversion.

Explicitly saved selections are retained. Initialization failure does not trigger an automatic switch to another encoder.

File: h265_software.md
