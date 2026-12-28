**You can record system audio and microphone audio separately or together.**

**Recording target**
In screen-recording modes, the system-audio and microphone icons determine whether audio is included. Turning both off saves video only. The 'Audio only' submenu records without video: MP3 saves as .mp3, AAC as .m4a, Opus as .ogg, FLAC as .flac, and PCM as .wav.

- **AAC (.m4a)**: Efficient compression can save space at similar audio quality.
  - Some high-frequency detail may be lost below 128 kbps. / 256 kbps is a suitable high-quality choice for music; the benefit of increasing it to 320 kbps may be small, depending on the source and encoder.
  - Latency: medium to high.
  - In theory, AAC at 128 kbps can sound comparable to MP3 at 160–192 kbps. Results vary with the source and encoder.
- **Opus (.ogg)**: A next-generation, royalty-free codec offering excellent audio quality even at low bitrates (64–128 kbps).
  - Offers the highest compression efficiency and the lowest latency.
  - Recommended range for stereo music: 96–128 kbps. Higher bitrates offer only small additional benefits.
  - Older devices, such as MP3 players, may not support playback.
- **MP3 (.mp3)**: Its long-established support provides good compatibility with older devices and programs.
  - Lower compression efficiency means higher bitrates are needed to maintain high audio quality.
- **FLAC (.flac)**: Lossless compression. Quality matches PCM with a smaller file. The saving depends on the audio.
  - In video, FLAC is available only in MKV. Older devices and some editing programs may not open it.
- **PCM (.wav)**: Lossless audio with a larger file size.

**Audio options**
**Channels**
- **Stereo:** Two channels. The left and right speakers can play different sounds.
- **Mono:** One channel.
- **4 channels (Quad), 5.1, 7.1:** Stereo supplies the front left and right. Mono is shared between the front speakers. Other unused channels are silent.
  AAC, Opus, FLAC and PCM support multichannel audio in these video containers:
  - AAC: MP4, AVI, MKV
  - Opus: MP4, MKV, WebM
  - FLAC: MKV
  - PCM: MP4, AVI
- **Keep input channels:** The system-audio layout takes priority if both inputs start on. If only the microphone starts on, its layout is used. If both start off, the track uses stereo. The layout stays fixed for the recording.
  If your audio device outputs 2.1, 3.1 or 3.0(back), select "Keep input channels" to record in that layout. AAC, FLAC and PCM support these layouts. Multichannel PCM can be saved in MP4, AVI or WAV, and multichannel FLAC in MKV or FLAC files.
  Recording with four or more channels has yet to be verified on physical audio devices.

**Device selection**
System audio records sound played through the selected output device. Sound played through a different output device may not be included. Microphone audio comes from the selected input device. The default device uses the system default when recording starts. Changing or disconnecting a device during recording may cause recording to fail.

**Volume amplification**
Overlapping or excessively loud system audio and microphone audio (including a webcam microphone) may cause distortion, so adjust device volumes as needed. System-audio capture may include all sound played through the output device. Selecting only one application's audio is not currently supported.

**How audio is saved**
Depending on 'Audio compression timing', audio uses a temporary MKA compressed with the selected codec during recording, (multichannel PCM uses WAV), or a temporary WAV containing the device's PCM/float format for compression after recording. WAV requires more free disk space. Temporary files created by the program are removed after successful saving and retained for recovery if saving fails.

**Errors and synchronization**
If microphone access is denied, the device and error code are reported. Check access settings in your Windows session and the device status. Running as administrator is not necessarily a solution. Paused intervals are excluded from recorded audio. Exact audio/video synchronization in long recordings still requires further validation.

**Format selection in 'Capture target → Audio only'**
MP3 saves as .mp3, AAC as .m4a, Opus as .ogg, FLAC as .flac, and PCM as .wav.
Returning to a screen-recording mode re-enables the audio-codec field. Bitrate, channels and sample rate remain configurable. The same MP3 sample-rate/bitrate limits apply.

**System audio, microphone and webcam ON/OFF during recording**
System audio and microphone audio can each be toggled during recording or pause. Use the toolbar icons or the assigned local or global shortcuts. This applies to both Windows automatic and direct encoder selection, and to both 'During recording' and 'After recording' audio compression. Audio-only recording also writes silence while both inputs are off.

**Detailed behavior**
OFF input is replaced with silence to preserve the timeline. Already processed or queued audio may cause a short delay before a change is heard. Once started, a device remains open through later OFF periods, so Windows may continue showing microphone use until recording ends. Actual sound during OFF periods is not saved.
If both inputs start OFF and are never turned on, the final video has no audio track. Turning either on creates an audio track with silence for OFF periods before and after it. These changes do not re-encode the video. Inputs cannot be toggled while saving.

**PCM and FLAC (16-bit)**
PCM stores audio without compression. Use MKV, AVI or MP4 for video, and WAV for audio-only recording.
FLAC compresses audio without quality loss. Use MKV for video, and a .flac file for audio-only recording.
Both show a fixed 16-bit depth in place of the audio bitrate.

**Opus for video recordings**
- Opus: available in MP4, MKV and WebM.
Changing the video format to MP4 or MKV selects AAC; WebM selects Opus. You can then choose another supported codec. Video formats do not change the audio-only target codec. Webcam-only recording uses the audio codecs supported by the selected video format.
Audio-only recording supports all five codecs.

Opus output settings support 24000/48000 Hz. Selecting an unsupported value changes it to 48000 Hz. Playback information may report Opus as 48000 Hz.
Audio compression follows the 'During recording' or 'After recording' option in Settings. During-recording compression copies the temporary audio into the final file. After-recording compression encodes the WAV audio.

**Codec-specific bitrate choices**
Bitrate choices depend on the codec. Values unsupported at the selected sample rate or channel count are disabled.