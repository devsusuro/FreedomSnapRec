**Entropy coder**
Selects the lossless coding method used to store image information. This is separate from choosing the video codec or image quality.
- **Range (custom table)**: preserves the existing coding method, with a custom probability table stored in the stream.
- **Range (default table)**: uses the predefined probability table.
- **Golomb-Rice**: an alternative lossless coding method. Speed and size depend on the content.
Stored samples are reconstructed losslessly. Selecting Golomb-Rice in HDR uses range coding. Encoding speed and file size vary with the content.

File: ffv1_coder.md
