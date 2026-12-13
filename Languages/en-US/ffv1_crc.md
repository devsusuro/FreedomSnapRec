**Record CRCs for corruption detection**
During encoding, checksums are stored with slices so a decoder or validation tool can detect later data corruption.
**This does not automatically scan the completed file or report scan results. It does not repair damaged data.**
Disabling CRC omits the checksums and may reduce checksum computation and storage costs. It does not change lossless RGB quality. CRC does not detect a screen captured incorrectly from the start or frames missed during capture.

File: ffv1_crc.md
