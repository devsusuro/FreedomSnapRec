namespace FreedomSnapRec;
public sealed partial class MainForm
{
    internal void CommitDrawingClearShortcut(string value)
    {
        try
        {
            EncoderSettingsForm.ValidateDrawingHistoryKey(value);
            CommitShortcut("DrawingClearKey",value);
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
