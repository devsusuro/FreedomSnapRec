**Use preceding and following pictures to improve compression**
B-frames can reduce file size, but may add latency and affect encoder/editor compatibility.

Zero disables B-frames. The setting limits the number of consecutive B-frames.
Direct selection offers only values verified in actual output. Windows SW is checked from 0 to 2; x264 and supported GPU encoders from 0 to 3. OpenH264 and Windows automatic selection do not offer B-frame changes.
With an automatic profile and B-frames enabled, Main is used. Baseline forces 0 while preserving the selected value. 4:4:4 retains its required profile.
Recording initialization checks actual output at the selected resolution/settings and reports an error if no B-frames are produced. It never silently changes to another encoder.

After GPU detection, the app checks candidates for the selected codec one at a time in the background. It starts with the selected encoder and then checks the other encoders for that codec. A selection change replaces the pending checks once the running check finishes. Completed results are reused when the test conditions match. Apply and recording initialization validate the actual settings.

H.264 with x264 or NVIDIA also supports B-frames in HDR10, HLG and HDR10+. Fixed QP zero uses zero B-frames with x264 or 0–3 with NVIDIA. H.264 HDR10+ uses MKV.

File: advanced_bframes.md
