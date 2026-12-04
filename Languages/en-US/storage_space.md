**Stop recording when available storage space reaches the configured limit.**

**Units**
One MB is calculated as 1,048,576 bytes. Change the value in Settings (gear icon).

**Behavior**
The save folder is checked before recording; recording cannot start at or below the limit. During recording, including pauses and audio-only recording, space is checked about every 250 ms. Reaching the limit initiates normal stop and save processing. If the check fails, recording stops and an error is reported.

**Limitations**
The threshold determines when to stop; it does not reserve space. Lossless recording, other programs and processing delays may exhaust storage between checks.
Creating the final file from temporary originals needs additional space. This option does not guarantee successful final saving. On failure, originals are retained and their paths are reported as before. Recovery may be possible after freeing space, but is not guaranteed.
No separate temporary folder is created.

File: storage_space.md
