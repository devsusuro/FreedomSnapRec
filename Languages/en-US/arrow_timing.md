**Arrow movement timing**

Configure recording rectangle and region screenshot timing separately in the Recording and Screenshot tabs of Settings (gear icon). Units: ms (1000ms = 1 second).
Initial repeat delay: pressing an arrow moves one pixel immediately, then waits before the first repeat. Range: 1–5000ms.
Subsequent repeat interval: time between repeats while held. Range: 1–1000ms.
In the recording rectangle, Movement accelerates with hold duration; Shift+arrow resizing uses the same acceleration.
Arrow movement in region screenshots does not accelerate. The webcam Crop and effect region windows use the Recording tab’s repeat settings. Use the arrow keys to move and Shift+arrow keys to resize by one source pixel at a time.
Preview rendering is separate from coordinate calculation. Actual display/repeat timing depends on Windows timers and PC load.
Save applies these values in memory; Cancel retains previous values. The INI is written on normal exit or explicit settings save in the main window.

File: arrow_timing.md
