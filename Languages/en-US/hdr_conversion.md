Choose the device that converts captured scRGB frames to HDR10 (PQ) or HLG encoder input according to the selected HDR format. Both formats use BT.2020 and 10 bits. Most encoders use 4:2:0. FFV1 HDR also supports 4:4:4.

**Auto (GPU name)**
Use the Windows default GPU named in parentheses. Fall back to the CPU if GPU initialization or conversion fails.

**Synthetic-frame conversion benchmark on Radeon 760M and Ryzen 5 8600G**
 - GPU: AMD Radeon 760M
 - CPU: AMD Ryzen 5 8600G

 * Resolution: CPU / GPU (time taken)
 - 1280×720	:	151ms	/	5ms
 - 1920×1080	:	340ms	/	10ms
 - 3840×2160	:	1,350ms	/	35ms


**Synthetic-frame conversion benchmark on GeForce RTX 5060 Ti and Ryzen 5 8600G**
 - GPU: NVIDIA GeForce RTX 5060 Ti
 - CPU: AMD Ryzen 5 8600G

 * Resolution: CPU / GPU (average time per frame)
 - 1280×720: 145.4 ms / 3.9 ms
 - 1920×1080: 322.2 ms / 7.8 ms
 - 3840×2160: 1,301.4 ms / 32.7 ms

This test used the same 10-bit 4:2:0 (P010) output as the Radeon test above. GPU times include upload and readback. The benchmark measured color conversion only.

**Select a GPU**
Choose a detected GPU from the list. An error is reported if the selected GPU is unavailable.

The conversion device is selected independently of the encoder. FFV1 RGB 10-bit (PQ) conversion runs on the CPU. Preserving FP16 scRGB bypasses PQ conversion. This setting does not apply to SDR recording.
Performance depends on transfer/readback costs and competing GPU workloads. This does not move the entire capture and effects composition pipeline to the GPU.
Visual output on an actual HDR monitor has not yet been verified.

File: hdr_conversion.md
