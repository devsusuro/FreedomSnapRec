**4:2:0**  
Stores brightness per pixel and one chroma sample per 2×2 block.

**4:4:4**  
Stores brightness and chroma per pixel, which helps preserve small colored text and thin lines.

**RGB 10-bit (PQ)**  
Converts R, G and B to PQ and stores each channel at 10 bits. Available with the CPU FFV1 encoder.

**Lossless storage**  
FFV1 preserves the pixels produced by color conversion. Use the separate option below to preserve FP16 scRGB values.

**Preserve FP16 scRGB values (experimental)**  
Available on NVIDIA Vulkan GPUs that pass the verification. Skips PQ conversion and 10-bit quantization. When webcam or drawing overlays are enabled, it stores the composited FP16 RGB values.

ffv1_hdr_format.md
