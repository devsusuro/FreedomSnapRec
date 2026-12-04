using System.Runtime.InteropServices;
namespace FreedomSnapRec;
public sealed partial class MainForm
{
    [DllImport("user32.dll",EntryPoint="IsWindowEnabled")]static extern bool DrawingOwnerEnabled(IntPtr window);
    readonly HashSet<Keys> settingsDrawingHeld=[];
    bool DrawingCommandsBlocked=>capturingKey||activePicker is not null||selectingRecordingArea||drawingController?.InputSuspended==true||
        (editingEncoderSettings&&(activeEncoderSettings is null||activeEncoderSettings.IsDisposed||shortcutDialog is {IsDisposed:false}))||
        (activeEncoderSettings is {IsDisposed:false,IsHandleCreated:true} owner&&!DrawingOwnerEnabled(owner.Handle))||
        Application.OpenForms.Cast<Form>().Any(f=>f.Modal&&f.Visible);
    [DllImport("user32.dll",EntryPoint="GetFocus")]static extern IntPtr DrawingFocusedWindow();
    [DllImport("user32.dll",EntryPoint="GetForegroundWindow")]static extern IntPtr DrawingForegroundWindow();
    internal Func<IntPtr> DrawingForeground=DrawingForegroundWindow;
    bool DrawingClearCommandsBlocked
    {
        get{if(DrawingCommandsBlocked)return true;if(Control.FromChildHandle(DrawingForeground()) is null)return false;Control? control=Control.FromChildHandle(DrawingFocusedWindow())??Form.ActiveForm?.ActiveControl;while(control is ContainerControl container&&container.ActiveControl is not null)control=container.ActiveControl;return DrawingCommandsBlocked||control is TextBoxBase {ReadOnly:false}||control is ComboBox {DropDownStyle:ComboBoxStyle.DropDown};}
    }
    internal bool HandleSettingsDrawingKey(int message,Keys key,bool repeat)
    {
        Keys code=key&Keys.KeyCode;
        if(message is 0x101 or 0x105)return settingsDrawingHeld.Remove(code);
        if(message is not (0x100 or 0x104))return false;
        if(settingsDrawingHeld.Contains(code)){if(repeat)return true;settingsDrawingHeld.Remove(code);}
        if(Form.ActiveForm!=activeEncoderSettings||activeEncoderSettings is null||DrawingCommandsBlocked||drawingController?.CanClear!=true)return false;
        bool clear=false;
        if(!string.IsNullOrWhiteSpace(settings.DrawingClearKey))
        {
            var binding=Native.ParseKey(settings.DrawingClearKey);uint modifiers=((key&Keys.Control)!=0?2u:0)|((key&Keys.Alt)!=0?1u:0)|((key&Keys.Shift)!=0?4u:0);
            clear=(binding.Mod&7)==modifiers&&binding.Key==(uint)code;
        }
        if(key==Keys.Escape&&drawingController?.CanEscape!=true)return false;
        if(clear&&DrawingClearCommandsBlocked)return false;
        if(key!=Keys.Escape&&!clear)return false;
        settingsDrawingHeld.Add(code);if(repeat)return true;
        if(key==Keys.Escape){drawingController.Toolbar.ValuePopup?.Close();drawingController.Select(DrawingTool.Pointer);RefreshDrawingEscape();return true;}
        return drawingController.HandleHistoryKey(key);
    }
}
