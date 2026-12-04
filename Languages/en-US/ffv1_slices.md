**FFV1 slice count, coder and context model affect size and speed, not restored image quality.**

**Slice count**
Divides each frame into regions that can be processed by multiple CPU threads, affecting encoding and decoding performance.
In Automatic mode, FFmpeg chooses the partitioning for the frame dimensions. Explicit choices are 4, 6, 9, 12, 16, 24, 32 and 64.
More slices are not always faster and may increase file size by reducing compression efficiency. Compare settings on your own hardware and resolution. Apply checks the actual encoder and reports unsupported combinations.
Stored samples are reconstructed losslessly regardless of slice count. CPU SDR uses the main window’s keyframe interval. Vulkan stores every frame as a keyframe.

**Automatic with GPU(Vulkan)**
Automatic uses the GPU encoder's partitioning, which differs from CPU. Reusing a small CPU slice count can severely limit GPU parallelism and be very slow. CPU/GPU performance differs even at the same slice count. Coder, context and CRC choices also apply to GPU.

File: ffv1_slices.md
