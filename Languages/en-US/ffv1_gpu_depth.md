**GPU parallelism depth**
Controls how many frames can be in flight on the GPU. Range: 1–16. It is not a GPU core or thread count.
Higher values may improve throughput but increase memory use and output/drain buffering. Excessive values can be slower or fail resource allocation. Start at 2 and compare 4 or 8; compare 1 when low buffering matters.
Does not change lossless quality. Applies only to FFV1 Vulkan, not CPU encoding. Actual encoder initialization is tested before applying.

File: ffv1_gpu_depth.md
