**Quality goal (Tune)**
‘Default’ uses the encoder’s own tuning. Tunes the encoder toward a particular optimization goal.
SVT-AV1: vq (visual quality), psnr (pixel error metric), ssim (structural similarity).
rav1e: psychovisual or psnr. libaom-av1: psnr or ssim.
Only supported goals are listed. Restricted goals such as SVT IQ are not offered in this phase.

SVT low latency fixes Tune to PSNR and disables the choice. The prior preference is retained and restored when low latency is turned off.

File: av1_tune.md
