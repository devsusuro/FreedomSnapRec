**Shortcut changes take effect immediately. Shortcuts are saved to the INI when you exit normally or save settings.**

**PrintScreen input**
In a new profile, PrintScreen captures only the active window’s client area.
You can assign PrintScreen alone or use a combination such as Ctrl+PrintScreen. PrintScreen is also recognized when Windows delivers it only on key release. If shortcut overlap is disabled and Windows screen capture or another program takes the key, global registration may fail and a notice appears.

**=== Behavior details ===**
**When changes apply**
While you enter a shortcut, the existing global recording shortcuts are temporarily unregistered to prevent accidental recording. The new shortcut is registered as soon as you finish entering it. Shortcuts are saved to the INI when you exit normally or save settings. Canceling restores the previous registration.

**Conflicts**
Webcam and text display can use the same shortcut as Mouse effects display. If global shortcut overlap is disabled and another instance or program has registered the key, a registration failure notice appears. Use the main window button for that function or assign a different key.

Shortcut fields that fail registration at startup turn orange, RGB(255,158,62). A single notice lists the failed shortcuts at startup, and those failures are not reported again during the session. A newly assigned shortcut that fails registration is reported separately. Successful registration or clearing restores the original background. If you enter a shortcut that is already assigned, the new assignment is rejected and the existing field is highlighted. Clear the existing shortcut before assigning it again. Press Space to close registration failure and conflict notices. Windows-reserved keys and keys taken by other programs can cause registration failures.

File: hotkeys.md
