**Screenshot processing mode**
Choose Normal or Speed priority. The selection is stored as ScreenshotProcessingMode in the current INI. Save applies the choice; Cancel leaves it unchanged.

**Normal**
Preserves the previous behavior: create and release the capture session for every screenshot. Desktop Duplication waits about one second for a valid desktop image before using a GDI screen copy. Use this mode for comparison if a problem occurs.

**Speed priority**
Reuses the capture session when target, region, API and cursor settings match. Desktop Duplication waits about 80ms without a valid image before copying the current screen with GDI. This is a waiting budget, not an 80ms guarantee for initialization, capture, compression and disk writing combined.
WGC discards frames queued before the current request and waits for a fresh frame. If none arrives within about 150ms, it releases the session and retries using Normal. It never substitutes the previous screenshot. Static scenes or some applications may see little benefit or become slower due to reinitialization.

**Recovery and resources**
Target, bounds, capture API or cursor changes, display reconfiguration and power suspend/resume invalidate the retained session. A capture error triggers one recreation; if it still fails, Normal is retried. Unrecoverable errors are reported.
The retained session is released after roughly 30 idle seconds and recreated on demand. The Windows yellow border may remain while a WGC session is retained. Its GPU/system memory is separate from the screenshot save queue memory budget.

**Quality and scope**
Image quality and save-quality settings are the same in both modes, but some screen content may capture differently. The GDI fallback may be used more often; compare with Normal for games and GPU-rendered content.
Capture/save separation applies to both modes. PNG/JPG quality, subsampling and save queue settings remain unchanged. Direct window-image capture remains the first path, with WGC as its fallback. Region-selection freezing already uses a direct screen copy and is unchanged. Video recording and audio are unaffected.

**Screenshots during recording**
While recording with Desktop Duplication, screenshots use a GDI desktop copy to avoid opening a second duplication session on the same monitor. This applies to Normal and Speed priority without changing video capture. Current uncompressed screen pixels are saved directly, so PNG is lossless; JPG keeps the selected quality and subsampling. HDR, protected content and some GPU-only surfaces may differ in color or capture results.

File: screenshot_processing.md
