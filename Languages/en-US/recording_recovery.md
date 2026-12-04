**Recover unfinished recordings after an abnormal exit**
Recovery scans the recording folder at startup and includes the configured webcam folder when separate storage is enabled. To scan again, go to Settings → Recording → Recover unfinished recordings. The scan does not recurse into subfolders.
While the recovery window is open, you can drag the main window by its title bar and use screenshot shortcuts, including during recovery. The default shortcut for a recording-area screenshot is Alt+2.

**Sources**
.video.source.mkv, .source.mp4, .source.system.wav and .source.mic.wav are grouped by recording name, including files left by earlier versions. Sources reserved or being written by another running instance are excluded and checked again when recovery starts.

**Output**
Select a destination folder when you recover a recording or choose Recover All. If the source drive is low on space, choose another drive. Recovery writes its working files there as well. Recover All uses the selected folder for the entire batch.
Readable video is copied into a new MKV without re-encoding. Audio inputs are mixed in the original recording's channel layout and saved as AAC at up to 192 kbps. Audio-only recovery saves to M4A. If AAC cannot preserve that layout, recovery uses FLAC in MKV or WAV for audio-only output. The result flags omitted tracks and any channel layout that needs checking.
Recovery is marked partial when a source is omitted or damaged audio could only be recovered in part. A single AAC track that already meets the MKV recovery settings is copied if it passes decoding verification.
Current codec, quality, and naming settings are not retroactively applied. A new recovered_date_time_number name avoids overwriting existing files.

**Preservation and safety**
Success, failure and cancellation never delete or overwrite original sources or completed recordings. Only this operation's repaired WAV copies and partial output are cleaned up. Check the result before managing originals manually. Sources left in the folder may be listed at the next startup.
Additional free space is required for repaired copies and output. Wait for completion or use Cancel recovery.

**Limits**
Data never written to disk cannot be recovered. Damage may permit only partial recovery or none. Video from MP4 files missing required index information is not supported; separate WAV audio may still be recovered. Even readable MKV files may contain damaged sections; play the result to check it.
Temporary WAV files for inputs first enabled during recording can contain a start offset, which recovery applies. Sources without timing information may still have an audio/video offset. Check synchronization after recovery. BandiFix bfix files are unsupported.

**Audio compressed during recording**
Recovery also accepts MKA and WAV files left by live audio compression. It reads the audio start time from the .source.audio-layout file or the MKA itself. If the start time cannot be verified, the recovery result flags it.

File: recording_recovery.md
