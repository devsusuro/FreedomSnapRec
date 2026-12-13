**The encoding queue buffers frames to absorb brief delivery delays.**

**Scope**
Applies to direct encoder selection. NVIDIA’s GPU-memory path, Windows automatic selection and audio-only recording use separate paths. The queue cannot be changed while recording, paused or saving.

**Choices**
Automatic / 2 / 4 / 8 / 16 / 32 / 48 / 64 frames. Manual choices use that exact count and ignore the automatic queue memory limit.

**Automatic calculation**
Frame size is width × height × bytes per pixel. SDR uses four bytes per pixel and FP16 HDR uses eight. Automatic uses the largest whole number of frames that fits. There is no cap at 8 or 64 frames.
At a limit of 128 MB, FHD fits 16 SDR or 8 HDR frames. UHD fits 4 SDR or 2 HDR frames. One MB is 1,048,576 bytes. The program recalculates using the actual recording dimensions.

**Effects and limits**
More buffering can absorb short stalls during initialization or other work. If encoding remains slower than recording, the queue will still fill and frames can be skipped. This does not guarantee zero frame loss. More queued frames may take longer to drain when stopping.

**Memory and persistence**
MB means 1024x1024 bytes. The estimate covers queued frame data only, excluding capture buffers, frames being processed, encoders and the rest of the application. Capacity is recalculated from actual target dimensions when recording starts. Settings are stored per INI profile.

File: encoding_queue.md
