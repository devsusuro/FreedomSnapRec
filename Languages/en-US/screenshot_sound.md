**Screenshot sound**

Only WAV is supported. Playback is fast.

Plays once after a screenshot is saved successfully. Cancelling selection or a save failure plays no sound.

**Sound file**
Use a PCM WAV file. The sound folder includes shutter1.wav through shutter7.wav and the supplied source notice.
Use Change to select a WAV, or type its path. Press Enter or leave the field to commit a typed path. Clear removes the setting without deleting the file. An empty path is silent.
The checkbox and path are kept in memory when changed; the INI is written on normal exit or explicit settings save.

**Relative paths**
Paths are relative to the executable folder, not the working directory or INI location.
Files inside the program folder are stored as relative paths such as .\sound\shutter2.wav. External files use absolute paths. Move sound along with the program folder to retain a relative path.

**Playback**
The WAV is preloaded into memory instead of being read for every screenshot. Selecting another file refreshes the cache.
Missing or unreadable files never undo a saved screenshot; a sound error appears in the status text.
When recording computer audio, the effect may also be included in the recording.

**Preview**
The Preview button plays the selected WAV regardless of the sound checkbox. It does not change the checkbox or selected path.
Change opens the file chooser in the selected file’s folder, even if the file was removed but its folder remains. An empty path or missing folder falls back to the program’s sound folder.

File: screenshot_sound.md
