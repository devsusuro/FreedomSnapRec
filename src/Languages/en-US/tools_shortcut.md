If FFmpeg is already in D:\utils\FFmpeg\, create a shortcut named tools in the program folder and point it to that directory. You can then use the default path, .\tools.

To create the shortcut, right-click in Windows File Explorer and choose **New → Shortcut**.

**If the program folder contains a tools directory, the default path gives that directory priority over the shortcut.** To use the shortcut in that case, enter .\tools.lnk as the tools path.

You can also create a directory junction, a special kind of folder link that Windows does not offer in its standard right-click menu. For example, copying a junction in File Explorer copies the folder it points to.

**When the tools folder is a network location**
If the tools folder is a shared folder on another PC or a network drive (including a shortcut that points to one), the program asks at startup whether it may run ffmpeg.exe and ffprobe.exe from that folder.
Choose Yes to use the folder; you are not asked again. Choose No to revert to the default folder (.\tools).
You are not asked when you set the folder yourself in Settings → Tools and save. The answer is remembered per Windows account, so another PC or account asks again.