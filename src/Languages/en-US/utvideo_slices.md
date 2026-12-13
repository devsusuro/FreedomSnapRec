**Slice count**
Divides a frame into regions. Select 0 to let FFmpeg choose based on image height.
Explicit counts are 1–256, but cannot exceed the image height. Slices affect compression and decoder parallelism. This FFmpeg encoder uses frame-level threading; increasing slices does not necessarily improve encoding throughput as it might with FFV1.
RGB restoration remains lossless. Every frame is a keyframe, so there is no separate keyframe interval.

File: utvideo_slices.md
