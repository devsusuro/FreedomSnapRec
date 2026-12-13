**Automatic selection**
Uses the supported resolution with the smallest pixel area that covers both the width and height of the webcam display area before cropping.
The display area is calculated using each candidate resolution's aspect ratio.
- For a 600 × 300 display area, selects 640 × 360 when that format is supported.
- For a 300 × 400 display area, selects 640 × 480 when that format is supported.
The result depends on the webcam's supported formats. If none covers the required size, the largest available resolution is used.
MJPG is preferred when the resolution and FPS conditions are otherwise equal.

**MJPEG (MJPG)**
Lossy compression / Less USB data / Decoding can add CPU load / Useful for high-resolution, high-FPS capture

**YUY2**
Uncompressed / More USB data / No decompression required / USB bandwidth may limit FPS at high resolutions

These are webcam input formats, not direct settings for the saved file codec or size.

File: webcam_input_format.md
