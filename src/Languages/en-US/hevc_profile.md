**Compression format and playback compatibility**
Profiles constrain compression features, chroma and bit depth; players and editors need support for the chosen profile.

4:2:0 / 8-bit offers Automatic and Main. Automatic displays an observed output profile.
Other supported formats select the required profile automatically. 4:2:2 and 4:4:4 use Range Extensions profiles.
- 4:2:0 / 10-bit: Main 10
- 4:2:2 / 8-bit: Range Extensions (4:2:2 · 8 bit)
- 4:2:2 / 10-bit: Main 4:2:2 10
- 4:4:4 / 8-bit: Main 4:4:4
- 4:4:4 / 10-bit: Main 4:4:4 10
Profile selection is then locked while preserving the normal Auto/Main preference.

AMD H265 requires at least 256×128 pixels after even-size padding. Smaller sizes can hang the AMD graphics driver, so neither checks nor recording are started. In automatic encoding, PCs with an AMD GPU do not use the GPU for H265 video below this size.

Apply and recording initialization verify profile, chroma and bit depth. Reset restores this H265 draft to Auto / 4:2:0 / 8-bit / B-frames 0 and takes effect after Apply; H264 settings are unaffected.