**Sharpness of color boundaries**
Chroma format describes how densely color is stored relative to brightness.

- 4:2:0 reduces color detail to save space and processing.
- 4:2:2 retains more color detail than 4:2:0.
- 4:4:4 preserves color samples and may improve small colored text and fine lines. It does not eliminate compression loss.

**Supported encoders**
Use H264 Direct → CPU(SW) → x264, or a supported NVIDIA NVENC GPU. Actual encoder initialization and the chroma format in the output SPS at the selected bit depth are checked before enabling the choice. NVIDIA model and driver support varies.
Windows SW, OpenH264, current AMD/Intel paths and Windows automatic selection use 4:2:0. Selecting a chroma format never silently switches GPU encoding to CPU. On an AMD PC, select CPU(SW) and x264 explicitly.

**Profile**
4:2:2 uses High 4:2:2 and 4:4:4 uses High 4:4:4 Predictive. At fixed QP 0, x264 uses the High 4:4:4 Predictive profile for 4:2:2 as well. Both preserve your normal profile preference. x264 and supported NVIDIA NVENC encoders offer 10-bit SDR after an output check. The x264 lossless mode excludes 4:2:2.

Player/editor support for H264 4:2:2 and 4:4:4 varies. x264 is CPU encoding and can require substantial CPU time at high resolution/FPS.

File: advanced_chroma.md
