namespace FreedomSnapRec;
public sealed partial class MainForm
{
    Keys heldCompactKey=Keys.None;
    void InitializeCompactShortcut()
    {
        Hotkey("CompactKey",L.T("compact.localKey"),settings.CompactKey);
        compactButton.MouseEnter+=(_,_)=>RefreshCompactShortcutHint();RefreshCompactShortcutHint();
    }
    void RefreshCompactShortcutHint()
    {
        string key=string.IsNullOrWhiteSpace(settings.CompactKey)?L.T("hotkeys.none"):settings.CompactKey;
        recordHint.SetToolTip(compactButton,L.T(compact?"compact.expandHint":"compact.collapseHint")+"\n"+L.T("compact.shortcutHint",key));
    }
    bool TryToggleCompactShortcut(Keys key,bool repeat,bool released)
    {
        if(LocalShortcutsBlocked||string.IsNullOrWhiteSpace(settings.CompactKey)||!compactButton.Enabled)return false;
        try
        {
            var binding=Native.ParseKey(settings.CompactKey);uint mods=((key&Keys.Control)!=0?2u:0)|((key&Keys.Alt)!=0?1u:0)|((key&Keys.Shift)!=0?4u:0);
            if((binding.Mod&7)!=mods||binding.Key!=(uint)(key&Keys.KeyCode))return false;
        }
        catch(ArgumentException){return false;}
        if(repeat)return true;heldCompactKey=released?Keys.None:key&Keys.KeyCode;Try(ToggleCompact);return true;
    }
    bool ConsumeCompactShortcutRelease(int message,Keys key,bool repeat)
    {
        if(heldCompactKey==Keys.None||(key&Keys.KeyCode)!=heldCompactKey)return false;
        if(message is 0x101 or 0x105){heldCompactKey=Keys.None;return true;}
        if(message is 0x100 or 0x104){if(repeat)return true;heldCompactKey=Keys.None;}
        return false;
    }
}
