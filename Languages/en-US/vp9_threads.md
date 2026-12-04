**Row multithreading**
Lets the VP9 encoder process rows across multiple CPU cores. It can improve throughput depending on the CPU, dimensions and image content.
Disabling this does not disable all multithreading; other encoder parallelism may remain. It is not GPU encoding.

File: vp9_threads.md
