**x264**
A CPU H.264 encoder (libx264) that supports fixed QP and QP ranges. Supported combinations of 4:2:0, 4:2:2 and 4:4:4, 8- or 10-bit depth, and B-frames are available under Advanced options. FFmpeg with GPL and libx264 support is required.

**Windows SW(H264)**
Uses the Windows Media Foundation software H.264 encoder (h264_mf). This is not GPU encoding; quality is passed as a Windows quality value. Direct QP adjustment and the QP adjustment mode are not used with this selection. The same quality number does not guarantee equal quality or file size with another encoder.
The B-frame selector offers verified values from 0 to 2 under Advanced options.

**OpenH264 (removed from direct selection after issues were found)**
Windows automatic selection uses libopenh264 for post-recording H.264 conversion when a positive keyframe interval is set.
**Issues found**: Tests with the current FFmpeg (9.0.2)/OpenH264 combination showed drawing strokes that were intact before compression becoming broken afterward.
Seeking could also freeze the image with keyframes set to zero (automatic). The user confirmed normal behavior with a two-second keyframe interval.
Additional recording tests reproduced residual red dots after drawings were cleared. The same tests showed no residual images with Windows SW. This does not imply the same issue occurs in every environment.
If using OpenH264, a manually specified keyframe interval is recommended.

**Visibility and storage**
This row appears for H.264 screen recording. The selection is stored in the settings file.

**When selection is enabled**
Used for direct H.264 CPU recording.
The selection is retained when switching encoders. Help remains available.

File: h264_software.md
