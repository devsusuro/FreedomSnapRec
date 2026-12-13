**Audio compression timing**

: Choosing During recording can reduce audio compression work after stopping.

**During recording**
A separate FFmpeg process mixes computer audio and microphone audio. AAC, MP3 and Opus are compressed during recording when selected. PCM remains uncompressed. Finalization combines the prepared track with video without another audio encode.
This uses additional CPU resources while recording. Total saving time also depends on video post-processing and storage speed, so it is not always shorter.

**After recording**
This preserves the existing method. Device audio is stored as WAV, then mixed and compressed after stopping. It reduces compression work during recording but uses larger temporary audio files and requires compression time after stopping.

**Synchronization and pause**
Devices with different sample rates are converted to the selected sample rate and channels. Silent periods are retained; paused periods are omitted. With Windows automatic selection, live audio compression starts at the video engine's recording-start notification.

**Queue and recovery**
PCM data waiting for live audio compression is limited to 64 MB in total, separately from the video queue. Overflow or compression failure stops recording and reports an error instead of silently discarding audio.
Live audio temporary files use .source.audio.mka. After an abnormal exit, recorded portions can be processed by Unfinished recording recovery. The final portion and data not yet written may be unavailable. Temporary files are removed after successful saving.

**Settings**
INI key AudioCompressionTiming: After = After recording, During = During recording. Applies to the next recording.

Opus video audio supports both compression timings. Audio-only targets include MP3 (.mp3), AAC (.m4a), Opus (.ogg) and PCM (.wav). Interrupted WebM recordings can be recovered to MKV using the existing recovery feature.

File: audio_compression.md
