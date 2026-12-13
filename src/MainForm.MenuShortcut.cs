namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly ToolTip settingsHint=new(){AutoPopDelay=12000,ShowAlways=true};
    Keys heldMenuKey=Keys.None;
    void InitializeMenuShortcut()
    {
        Hotkey("MenuKey",L.T("menu.localKey"),settings.MenuKey);
        foreach(var field in new[]{"MinimizeKey","CaptionPositionKey"})
        {
            Hotkey(field,ShortcutLabel(field),GetShortcut(field));
        }
        advancedSettings.MouseEnter+=(_,_)=>RefreshMenuShortcutHint();Disposed+=(_,_)=>settingsHint.Dispose();RefreshMenuShortcutHint();
    }
    void RefreshMenuShortcutHint()=>settingsHint.SetToolTip(advancedSettings,L.T("settings.button")+"\n"+L.T("menu.current",string.IsNullOrWhiteSpace(settings.MenuKey)?L.T("hotkeys.none"):settings.MenuKey));
    bool TryOpenMenuShortcut(Keys key,bool repeat,bool released)
    {
        if(Form.ActiveForm!=this||LocalShortcutsBlocked||!advancedSettings.Enabled||!advancedSettings.Visible||string.IsNullOrWhiteSpace(settings.MenuKey))return false;
        if(key==Keys.Escape&&drawingController?.CanEscape==true)return false;
        try
        {
            var binding=Native.ParseKey(settings.MenuKey);uint mods=((key&Keys.Control)!=0?2u:0)|((key&Keys.Alt)!=0?1u:0)|((key&Keys.Shift)!=0?4u:0);
            if((binding.Mod&7)!=mods||binding.Key!=(uint)(key&Keys.KeyCode))return false;
        }
        catch(ArgumentException){return false;}
        if(repeat)return true;heldMenuKey=released?Keys.None:key&Keys.KeyCode;Try(OpenAdvancedSettings);return true;
    }
    bool ConsumeMenuShortcutRelease(int message,Keys key,bool repeat)
    {
        if(heldMenuKey==Keys.None||(key&Keys.KeyCode)!=heldMenuKey)return false;
        if(message is 0x101 or 0x105){heldMenuKey=Keys.None;return true;}
        if(message is 0x100 or 0x104){if(repeat)return true;heldMenuKey=Keys.None;}
        return false;
    }
}
