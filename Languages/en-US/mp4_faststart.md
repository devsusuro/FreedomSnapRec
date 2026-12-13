**Optimize MP4 for online playback (faststart)**
**Enabling this option may increase the time needed to save after recording.**
This option is optional for typical playback and editing on your PC. It is generally unnecessary when uploading to services such as YouTube that process the video themselves.
It has been suggested that enabling this option lets YouTube start encoding before the upload finishes. That behavior has yet to be verified.

Applies when finalizing video MP4 files. Does not apply to MKV, AVI or audio-only M4A.

It does not affect image quality or encoding speed.

**On**
Places the MP4 index required for playback (moov) at the beginning of the file. This can help playback while downloading, so enabling it is recommended when serving videos from your own server.
The current saving workflow performs an extra pass to move the index to the beginning, so larger files or slower storage may take longer to finish after recording.

**Off**
Skips the extra relocation pass. Normal local playback, seeking and editing of a completed MP4 generally remain available. Online playback may start later or require a full download depending on the server and player.

File: mp4_faststart.md
