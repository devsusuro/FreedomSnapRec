**Sharpness of color boundaries**
Chroma format describes how densely color is stored relative to brightness.
- 4:2:0 reduces horizontal and vertical chroma sampling.
- 4:2:2 reduces horizontal chroma sampling while retaining vertical sampling.
- 4:4:4 preserves chroma samples and may improve fine colored text/lines; it does not eliminate compression loss.

Selectable for Direct CPU libaom-av1/rav1e. SVT-AV1 stays at 4:2:0. GPU and Windows automatic paths retain 4:2:0 while preserving the normal preference. Encoders are never silently changed.

File: av1_chroma.md
