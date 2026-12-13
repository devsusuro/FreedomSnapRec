namespace FreedomSnapRec;
internal static class ShortcutHints
{
    internal static string Global(string? key)=>L.T("hotkeys.currentGlobal",string.IsNullOrWhiteSpace(key)?L.T("hotkeys.none"):key);
    internal static string Local(string? key)=>string.IsNullOrWhiteSpace(key)?L.T("hotkeys.localNone"):key;
}
