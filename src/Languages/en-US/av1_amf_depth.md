**GPU parallelism depth**
Limits the number of frames queued or processed by AMD AMF to a value from 1 to 42.
Lower values can reduce buffering/drain latency but reduce throughput. Higher values may overlap work while increasing memory and latency, without a guaranteed speed gain. This is not a GPU core count.
Checked with the selected preset and usage during actual initialization. Does not affect other codecs or AV1 CPU/NVIDIA/Intel.

File: av1_amf_depth.md
