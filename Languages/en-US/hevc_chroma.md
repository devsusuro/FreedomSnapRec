**Sharpness of color boundaries**
Chroma format describes how densely color is stored relative to brightness.

- 4:2:0 reduces horizontal and vertical chroma sampling.
- 4:2:2 reduces horizontal chroma sampling while retaining vertical sampling.
- 4:4:4 preserves chroma samples and may improve fine colored text or lines; it does not eliminate compression loss.

Direct x265 and supported NVIDIA NVENC offer 4:2:0, 4:2:2, and 4:4:4. AMD AMF, Kvazaar, Intel QSV, and Windows automatic use 4:2:0. Apply and recording initialization verify the output SPS without silently changing encoders.

File: hevc_chroma.md
