**Compression features and playback compatibility**
An H264 profile defines which compression tools the encoder may use. The playback device or editor must support it.

- Baseline: simpler tools, useful for compatibility with older devices.
- Main: allows more compression tools than Baseline.
- High: widely used for general high-quality H264 video.

Results also depend on the encoder and content. High does not add source color information. Automatic preserves the existing encoder default when B-frames are disabled. With B-frames enabled, Main is used; 4:4:4 keeps High 4:4:4 Predictive. Explicit selections are checked by initializing the actual encoder and inspecting its output profile. Unsupported combinations retain the previous setting.

Automatic displays the profile observed in an actual encoder test. Checking/unavailable states are shown instead of guessing. 4:4:4 forces High 4:4:4 Predictive and preserves your normal choice.

With x264 10-bit selected, 4:2:0 is fixed to High 10 and 4:4:4 to High 4:4:4 Predictive, preserving the normal profile preference.

File: advanced_profile.md
