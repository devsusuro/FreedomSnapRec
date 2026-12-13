**The automatic memory limit applies to queued frame data only.**

Range: 16–4096 MB. Applied only in Automatic mode, not manual 2/4/8/16/32/48/64-frame choices.

**Calculation**
Frame count = floor(limit in bytes ÷ (recording width × recording height × bytes per pixel)). SDR uses four bytes per pixel and FP16 HDR uses eight. There is no cap at 8 or 64 frames.
At a limit of 128 MB, FHD fits 16 SDR or 8 HDR frames. UHD fits 4 SDR or 2 HDR frames. One MB is 1,048,576 bytes. The program recalculates using the actual recording dimensions.

If one frame cannot fit, the program reports this before saving or recording. Increase the limit or reduce the area. Automatic does not silently exceed the limit.

This is not a total RAM or GPU VRAM limit. Capture and processing buffers use additional memory. Increasing it cannot resolve sustained encoding throughput shortages.

File: queue_memory.md
