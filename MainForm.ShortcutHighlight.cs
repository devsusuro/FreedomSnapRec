namespace FreedomSnapRec;
public sealed partial class MainForm
{
    string? pendingDisplacedShortcut;
    internal void OpenTargetShortcutsAt(string key)
    {
        OpenTargetShortcuts();
        int index=Array.IndexOf(TargetShortcutKeys,key);
        if(index<0)index=Array.IndexOf(LocalTargetShortcutKeys,key);
        if(index<0||shortcutDialog is not {IsDisposed:false} dialog)return;
        string local=LocalTargetShortcutKeys[index],global=TargetShortcutKeys[index];
        dialog.BeginInvoke(()=>
        {
            if(dialog.IsDisposed||!dialog.Visible)return;
            using var guard=HotkeyBox.SuppressFocusCapture();
            // Reveal one row and paint both scopes without entering shortcut capture.
            var left=inputs[local];var right=inputs[global];
            EncoderSettingsForm.RevealSearchSetting(left);
            EncoderSettingsForm.HighlightSearchSetting(right);
            if(left.Parent is {} lp)foreach(var label in lp.Controls.OfType<Label>())EncoderSettingsForm.HighlightSearchSetting(label);
            if(right.Parent is {} rp)foreach(var label in rp.Controls.OfType<Label>())EncoderSettingsForm.HighlightSearchSetting(label);
            dialog.ActiveControl=null;
        });
    }
    void RevealDisplacedShortcut(string key)
    {
        if(IsDisposed||closingMain)return;
        if(TargetShortcutKeys.Contains(key)||LocalTargetShortcutKeys.Contains(key)){OpenTargetShortcutsAt(key);return;}
        if(!inputs.TryGetValue(key,out var control)||control.IsDisposed)return;
        using var guard=HotkeyBox.SuppressFocusCapture();
        if(activeEncoderSettings is {IsDisposed:false} settingsForm)RevealMainSetting(control,settingsForm,ShortcutLabel(key));
        else
        {
            if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
            if(compact)SetCompact(false,false);
            Activate();EncoderSettingsForm.RevealSearchSetting(control);
        }
        if(control.Parent is {} row)foreach(var label in row.Controls.OfType<Label>())EncoderSettingsForm.HighlightSearchSetting(label);
    }
}
