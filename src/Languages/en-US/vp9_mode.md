**Processing mode**
- **Realtime**: prioritizes processing frames promptly during recording.
- **Good**: spends more effort on compression; recording FPS may decrease or completion may take longer.
Speed values have different effects depending on mode. The program offers 0–8 for realtime and 0–5 for good. Higher numbers prioritize speed.

- **Why Best is omitted:** Compression efficiency varies with the input and settings. The official FFmpeg documentation advises against Best because it is very slow and can produce lower quality than Good.

The same speed settings apply when HDR is enabled. Its 10-bit processing can require more throughput than SDR.

File: vp9_mode.md
