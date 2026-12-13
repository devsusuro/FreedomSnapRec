**Screenshot save queue memory limit**
PNG/JPG encoding and file writing run on a separate worker in capture order. You can take another screenshot while the previous one is saving. Only one capture can run at a time.

**Range**
Choose a limit from 16 to 4096MB. Save writes `ScreenshotQueueMemoryMB` to the current INI file. Cancel keeps the previous value.

**Examples with 128MB**
- FHD: about 8MB per image → about 16 images.
- UHD (4K): about 32MB per image → about 4 images.
- 4K HDR10 (PQ): about 127MB reserved during capture.
- 4K FP16 scRGB: about 95MB reserved during capture (about 169MB at 5K).

The default is **256MB** to accommodate 4K FP16 captures. For SDR-only capture, 128MB is generally enough.

The FHD and UHD examples use four bytes per uncompressed SDR pixel. The limit is based on image buffers before PNG/JPG compression. HDR capture also needs conversion buffers. Cropping can require additional image buffers, so fewer requests may fit.

**At the limit**
Captures in progress, screenshots being saved, and screenshots waiting to be saved all count toward the limit. If a capture exceeds the limit or the queue has too little space left, the program displays a message and declines the request. Accepted screenshots are saved in order, and their memory reservations are released after saving. Up to 64 requests can be outstanding.

**Memory and shutdown**
This is not a limit on total application memory. Capture devices, the frozen desktop used for region selection and temporary PNG/JPG encoder buffers require additional memory. Allocation failures can still occur. A failed save reports its error without stopping later jobs. Closing is blocked while images still need saving; wait for completion.

**Unchanged behavior**
Standard capture prepares a session for each request. Speed-priority capture reuses sessions when possible. Region, active-window and client-area screenshots share the save queue. Each request keeps the destination, format, quality and prefix selected at capture time. The shutter sound plays after saving succeeds.

File: screenshot_queue.md
