**Pictures referencing surrounding frames**
B-frames can improve compression but may add processing delay and affect playback/editing compatibility.

**Selection and support checks**
Zero disables B-frames. Values 1–3 limit consecutive B-frames; the encoder may use fewer depending on content.
x265 and supported NVIDIA NVENC or Intel QSV direct encoders expose only values verified by initialization and output inspection.
The current AMD AMF HEVC path produced no B-frames when requested, so editing remains disabled. Kvazaar hierarchical GOP is a different feature and is outside this 0–3 selection. Windows automatic selection keeps its existing behavior; final software conversion uses 0. Unsupported paths preserve the stored normal preference.

After GPU detection, the app checks candidates for the selected codec one at a time in the background. It starts with the selected encoder and then checks the other encoders for that codec. A selection change replaces the pending checks once the running check finishes. Completed results are reused when the test conditions match. Apply and recording initialization validate the actual settings.
Apply and recording initialization recheck actual recording settings. A positive request producing no B-frames, or a run exceeding the selected limit, reports an error without silently selecting another encoder.

HDR10+ also supports B-frames with x265 or NVIDIA, with all three metadata processing timings.

File: hevc_bframes.md
