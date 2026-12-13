**4:4:4 preserves color resolution for clearer colored text and edges.**

4:4:4
Color resolution is not reduced relative to brightness information. This helps preserve small colored text, thin colored lines, and program UI edges. At the same JPG quality, files may be larger than with 4:2:0. Preserving color resolution does not make JPG lossless; even 4:4:4 at quality 100 does not guarantee lossless output.
Recommended for text and UI captures because it preserves color edges.

4:2:2
A compromise between sharpness and file size.

4:2:0
Halves color resolution horizontally and vertically. The total color sample count is about one quarter of 4:4:4. This may reduce file size, but colored text and edges can bleed or blur. Brightness resolution and overall image pixel dimensions are unchanged. Raising JPG quality cannot restore color resolution already removed.

**Choosing a setting**
4:4:4 is suitable for small screenshot text and sharp UI. Try 4:2:0 when smaller files matter most. Use PNG to preserve original pixels exactly. This option applies only to JPG and is hidden for PNG. A 4:1:1 option is not provided.

**Relation to video**
Applies only to screenshot JPG encoding. It does not change video pixel format, color space or QP. The selected value is passed to the selected JPG encoder (Jpegli or libjpeg-turbo), so no additional external tool is required. Separate Huffman table or optimization options are not provided.

**Saving settings**
Choose independently of JPG quality and use this window's Save button to apply it in memory. The INI is written on normal exit or explicit settings save in the main window. The last saved JPG value is retained when switching to PNG or canceling.

File: jpeg_subsampling.md
