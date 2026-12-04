namespace FreedomSnapRec;
public sealed partial class MainForm
{
    internal void CommitDrawingClearShortcut(string value)
    {
        try
        {
            EncoderSettingsForm.ValidateDrawingClearShortcut(settings,value);
            settings.DrawingClearKey=value;MarkSettingsChanged();
            if(activeEncoderSettings is {IsDisposed:false} open)open.DrawingClearKeyBox.SetShortcut(value);
            RefreshDrawingClearShortcut();
        }
        catch{((HotkeyBox)inputs["DrawingClearKey"]).SetShortcut(settings.DrawingClearKey);throw;}
    }
    void RefreshDrawingClearShortcut()
    {
        ((HotkeyBox)inputs["DrawingClearKey"]).SetShortcut(settings.DrawingClearKey);
        drawingController?.Toolbar.RefreshButtons();RefreshDrawingEscape();
    }
}
