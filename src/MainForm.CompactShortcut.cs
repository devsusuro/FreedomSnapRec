namespace FreedomSnapRec;
public sealed partial class MainForm
{
    Keys heldCompactKey=Keys.None;
    Button mainClearAllShortcuts=null!;
    void InitializeCompactShortcut()
    {
        Hotkey("CompactKey",L.T("compact.localKey"),settings.CompactKey);
        compactButton.MouseEnter+=(_,_)=>RefreshCompactShortcutHint();RefreshCompactShortcutHint();
    }
    void InitializeShortcutCaution()
    {
        var row=new Panel{Name="shortcutCaution",Width=570,Height=34,TabStop=false};
        var label=new Label{Text=L.T("hotkeys.setupCaution"),AutoSize=true};
        row.Controls.Add(label);
        help.Add(row,"hotkey_setup_caution",L.T("hotkeys.setupCautionTitle"),L.T("hotkeys.setupCautionBody"));
        var button=row.Controls.OfType<Button>().Single();
        mainClearAllShortcuts=Button(row,L.T("hotkeys.clearAll"),()=>ClearShortcutGroup(MainShortcutKeys));
        mainClearAllShortcuts.Name="ClearAllMainShortcuts";
        void Align()
        {
            label.Location=new Point((row.ClientSize.Width-label.Width)/2,(row.ClientSize.Height-label.Height)/2);
            button.Location=new Point(label.Right+5,(row.ClientSize.Height-button.Height)/2);
            mainClearAllShortcuts.Location=new Point(button.Right+3,(row.ClientSize.Height-mainClearAllShortcuts.Height)/2);
        }
        label.SizeChanged+=(_,_)=>Align();row.SizeChanged+=(_,_)=>Align();button.SizeChanged+=(_,_)=>Align();
        mainClearAllShortcuts.SizeChanged+=(_,_)=>Align();
        Align();panel.Controls.Add(row);
    }
    void RefreshCompactShortcutHint()
    {
        string key=string.IsNullOrWhiteSpace(settings.CompactKey)?L.T("hotkeys.none"):settings.CompactKey;
        recordHint.SetToolTip(compactButton,L.T(compact?"compact.expandHint":"compact.collapseHint")+"\n"+L.T("compact.shortcutHint",key));
    }
    bool TryToggleCompactShortcut(Keys key,bool repeat,bool released)
    {
        if(LocalShortcutsBlocked||string.IsNullOrWhiteSpace(settings.CompactKey)||!compactButton.Enabled)return false;
        if(key==Keys.Escape&&(drawingController?.CanEscape==true||targetMenu.Visible))return false;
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
