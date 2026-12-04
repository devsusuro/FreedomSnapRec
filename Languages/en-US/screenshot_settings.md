**Formats**

- **PNG is lossless and preserves text and sharp edges.** Screens with sharp pixels and few colors can produce small files.
- **JPG uses lossy compression and lets you adjust quality and chroma subsampling.** Choosing PNG hides JPG-only options and keeps their values.

The same quality value can produce different image quality and file sizes depending on the encoder.

PNG interlacing and progressive JPG (which gradually sharpens the image as it loads) are disabled.

**Tools and limitations (technical details)**

Screenshots use Windows capture APIs. PNG uses the Windows image encoder, and JPG uses Jpegli or the regular JPEG encoder (libjpeg-turbo). Screenshots require neither FFmpeg nor extra image tools. Windows displays the yellow WGC border. Protected content or a lack of capture access can prevent saving. If capture fails, the app reports the error without saving a different screen in its place. Incomplete temporary files are removed.

**Static desktops with Desktop Duplication**

In Normal mode, if the first frame contains only pointer information, the app waits for a desktop image. If no desktop update arrives in about one second, Windows screen copying captures the same region. This does not affect the video capture method.

**Specific-window screenshots**

SnapRec requests an image using the selected window's handle. It targets that window even when another window is in front and uses its current bounds if it moves. If the target app does not support direct window capture, SnapRec tries WGC window capture without switching to monitor capture. Minimized, closed, or protected windows may not be captured.

File: screenshot_settings.md
