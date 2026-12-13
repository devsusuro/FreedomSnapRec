**Available encoders**
- **SVT-AV1**: Supports 4:2:0 at 8/10 bits.
    **Fast**
- **libaom-av1**: Supports 4:2:0/4:2:2/4:4:4 at 8/10 bits.
    **Advanced options available. Faster than rav1e, but some issues exist (see below).**
- **rav1e (not recommended)**: Supports 4:2:0/4:2:2/4:4:4 at 8/10 bits.
    **Advanced options available. Finishing a recording may take a few additional seconds (around 5 seconds?).**
    Based on tests with both regular and DirectX recording, rav1e is not recommended for recording.

Applies to direct CPU(SW) recording. With Windows automatic selection, initial capture uses the existing H264 path, followed by conversion to 4:2:0, 8-bit video using the selected AV1 software encoder after recording. This selection does not apply to direct GPU recording.
The same quality number can produce different image quality and file sizes across encoders. SVT-AV1 and libaom use CRF, while rav1e maps quality to a quantizer on a 0–255 scale. Advanced options exposes supported controls such as encoding speed and low latency.

12-bit encoding is outside the current scope. Initialization failure does not trigger an automatic switch to another encoder.

**libaom-av1: Playback caution with some players**
Seeking problems were observed in some players with videos recorded using libaom-av1 with MP4, fixed FPS, and automatic keyframes (0) in November 2026. Tests also confirmed normal seeking in the affected player after remuxing the same video data into MKV or adding periodic keyframes.
The affected video played correctly in other players.

File: av1_software.md
