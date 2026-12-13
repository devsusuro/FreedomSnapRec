# JPEG DCT algorithm

JPEG uses DCT (discrete cosine transform) to convert pixel blocks into values suitable for compression.

- **Accurate integer** · Calculates the transform accurately using integer arithmetic.
- **Fast integer** · Uses approximate integer arithmetic. Errors may be more noticeable at high quality settings, and the speed difference depends on the CPU.
- **Floating point** · Uses floating-point arithmetic. Results are generally similar to accurate integer DCT, and processing may take longer.

[libjpeg-turbo usage guide](https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.2.1/doc/usage.txt)

* File: jpeg-dct-help.md
