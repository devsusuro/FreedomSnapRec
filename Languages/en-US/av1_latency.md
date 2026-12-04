**Low latency**
Reduces reference/analysis buffering and may reduce end-of-recording drain time. It does not eliminate CPU encoding time, and may change quality, compression and size.
SVT-AV1 uses low-delay prediction, zero lookahead and no temporal filtering. Its CRF processing can become CQP in this mode, so the same quality number does not promise equivalent results. rav1e uses low_latency. libaom-av1 uses realtime usage and zero lookahead.
Applies to software encoding; Windows automatic mode applies it to the final AV1 conversion, not GPU capture.

File: av1_latency.md
