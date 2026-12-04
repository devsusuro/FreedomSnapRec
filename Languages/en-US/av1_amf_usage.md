**Encoding usage**
Selects the AMD encoder's usage policy.
General transcoding is for ordinary encoding. Low/ultra-low latency reduce buffering; High-quality usage families are not offered because some 10-bit combinations failed initialization. These are separate from the high_quality quality preset. Results may differ even at the same quality preset.
Low latency does not eliminate startup or GPU processing time. Drain time, compression and memory can change. Existing CQP/QP settings remain. Unsupported combinations report an initialization error.

File: av1_amf_usage.md
