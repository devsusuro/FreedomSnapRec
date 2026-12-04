**Explains Windows automatic selection and direct encoder selection.**

**Selection modes**
Windows automatic selection: lets Windows choose automatically.
Encoding is delegated to Windows Media Foundation. Enabling Request hardware encoding allows hardware encoders to be used, but does not guarantee GPU use or selection of a specific manufacturer.
Microsoft documentation (click to open):
https://learn.microsoft.com/en-us/windows/win32/medfound/mf-readwrite-enable-hardware-transforms

Direct selection lets you choose a supported software encoder, AMD AMF, NVIDIA NVENC, Intel QSV, or an FFV1 Vulkan device. GPU encoding requires support for the codec in the GPU and driver. An initialization error is reported and the encoder selection is retained.

**Recovery after abnormal termination**
Windows automatic selection currently records temporary video as MP4; direct encoder selection uses MKV. If an abnormal exit leaves required MP4 index information unfinished, video recovery can be harder than for a readable MKV. This difference comes from the current temporary storage formats rather than Windows automatic selection itself. Direct selection also cannot recover every damaged file or data never written to disk.
Choices already saved in an INI are preserved. Check leftover sources under Settings (gear icon) → Recording → Recover unfinished recordings.

File: encoding_mode.md
