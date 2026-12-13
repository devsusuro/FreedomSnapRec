**FFV1 Vulkan encoding and lossless RGB restoration were verified.**
However, GPU was slower than CPU in these tests.

**Short synthetic-video results** (CPU: AMD 8600g / GPU: AMD Radeon 760M)
- 1920×1080: CPU about 126fps / GPU about 57–61fps
- 3840×2160: CPU about 30fps / GPU about 15fps

**HDR recording test (NVIDIA GeForce RTX 5060 Ti)**
New frames processed with 10-bit 4:2:0 synthetic input set to 60 FPS.
- 1080p: CPU about 57 FPS / Vulkan about 18 FPS
- 4K: CPU about 28 FPS / Vulkan about 2.4 FPS

The output timeline stays at 60 FPS and repeats the previous frame when processing falls behind.

The first, SDR test used 8-bit RGB, FFV1 version 3, CRC enabled and all keyframes. CPU used four slices. GPU used its default partitioning, with additional partition and async-depth variants at 1080p. Actual recording FPS varies with content, settings, drivers and other workloads.
MKV/AVI encoding and exact decoded RGB restoration were verified. Playback compatibility needs separate validation.

**Keyframe limitation**
The program stores every frame as a keyframe in Vulkan recordings. It uses FFV1 version 3 for SDR and HDR 4:4:4, and version 4 for HDR 4:2:0 and FP16 scRGB preservation.

GPU can reduce CPU load without being faster. Reusing a small CPU slice count on GPU can be especially slow.

File: ffv1_gpu_performance.md
