**Prediction method**
Uses neighboring pixels to predict the current pixel. All choices preserve the same 8-bit RGB image losslessly.
- **Left**: the existing method, predicting from the left pixel.
- **Median**: another method using neighboring pixels. Speed and compression vary with content.
- **None**: disables pixel prediction, while retaining lossless compression.
No choice guarantees the fastest encoding or smallest file for every image.

File: utvideo_prediction.md
