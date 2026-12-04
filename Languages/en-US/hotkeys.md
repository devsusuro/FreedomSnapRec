**Click a shortcut field and press the actual key combination to apply it immediately. The INI is written on normal exit or explicit settings save.**

**Entering a shortcut**
Click the field to enter the “Press a key combination” state. Press Ctrl, Alt, Shift, and a regular key combination to display it.
Press Esc while entering a shortcut to cancel the change. In the four [When active] rows on the main window, click ESC to assign Esc or Clear to disable the shortcut.

**PrintScreen input**
PrintScreen alone and combinations such as Ctrl+PrintScreen are supported. PrintScreen input delivered only on key release is also recognized. With overlapping shortcuts disabled, global registration may fail if Windows screen capture or another program takes priority; a notice is then shown.

**=== Behavior details ===**
**When changes apply**
Existing global recording shortcuts are temporarily unregistered during entry to prevent accidental recording. When input completes, the new shortcut is registered immediately; the INI is written on normal exit or explicit settings save. Canceling restores the previous registration.

**Conflicts**
If a shortcut duplicates another in the same profile, the new assignment takes priority. The previous assignment is cleared and a notice is shown. By default, overlapping shortcuts are allowed and the app observes key input. If overlapping shortcuts are disabled and another instance or program already registered the same global shortcut, registration failure is reported. Use the main button for that function or assign another key. System-reserved combinations may also be unavailable.

Shortcut fields that fail registration at startup turn orange, RGB(255,158,62). Failures are collected into one startup notice rather than repeatedly reported during the session. Failure of a newly assigned shortcut is reported separately. Successful registration or clearing restores the original background. Registration-failure and duplicate/cleared-shortcut notices can be closed with Space. Windows-reserved keys, as well as other programs, can cause registration failure.
The screenshot shortcut appears after the sound settings below the area show/hide shortcut.

File: hotkeys.md
