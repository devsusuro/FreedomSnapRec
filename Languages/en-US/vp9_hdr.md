**VP9 HDR (experimental)**
Enable HDR in VP9 encoder advanced options. Direct CPU encoding (libvpx-vp9) supports MP4, MKV and WebM. Capture can target a region, monitor, specific window, or a supported DX11/DX12 game window. Region and monitor recording require Windows HDR on the capture monitor.

**Output format**
Records 10-bit BT.2020. HDR10 and HDR10+ use PQ. HLG uses the HLG transfer characteristic. 4:2:0 uses Profile 2, and 4:2:2/4:4:4 use Profile 3. Frames may repeat to keep a constant frame rate when processing falls behind.

**Luminance metadata**
The container stores mastering information for HDR10 and HDR10+. The test template uses BT.2020/D65, a maximum of 1000 nits and a minimum of 0.0001 nit. HLG does not use this static mastering information.

**Overlays and validation**
The common HDR compositor handles webcam crop/blur/mosaic/position/size, text, drawing, cursor and mouse effects. Only SDR overlay layers are converted to linear light for blending; the HDR screen is not reduced to 8-bit SDR. Display visibility and recording inclusion retain their separate existing behavior. Audio, pause and live overlay inclusion use the common recording session.

**Not verified on an actual HDR monitor.**
Synthetic HDR color/luminance/metadata, production recording sessions and file decoding are internally checked. Actual HDR desktop capture/playback, visual color/luminance, device disconnection, long-duration capture and real-time 4K throughput remain unverified. The current non-HDR monitor cannot verify those aspects. This is CPU encoding, not GPU encoding.

**MP4 internal compatibility**
MP4 is also supported. VP9 is copied from the intermediate MKV without re-encoding, preserving 10-bit BT.2020 and the selected transfer characteristic (PQ or HLG). File structure, seek and software decoding are checked; this does not guarantee correct HDR display in every player. VP9 Profile 2 and HDR output support depend on the player, GPU and operating system. Actual HDR monitor capture and visual verification remain unverified.

**Checks without an HDR monitor**
Two software decoders produced identical video results for MP4, MKV and WebM. On the current PC, 24 D3D11VA hardware-decoded frames also matched the software reference. This checks GPU decoding; it does not verify HDR monitor output or actual HDR desktop capture.

See hdr_recording.md for supported HDR chroma formats and encoder combinations.

File: vp9_hdr.md
