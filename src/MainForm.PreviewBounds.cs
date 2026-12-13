namespace FreedomSnapRec;
public sealed partial class MainForm
{
    internal bool TryOverlayPreviewBounds(out Rectangle bounds)
    {
        bounds=settings.Area;
        switch(settings.CaptureTarget)
        {
            case "Rectangle":bounds=area.CaptureArea;break;
            case "Display":
                var display=Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==settings.CaptureDisplay);
                if(display is null)return false;
                bounds=display.Bounds;break;
            case "Window":case "GameWindow":
                var window=new IntPtr(settings.CaptureWindowHandle);
                if(window==IntPtr.Zero||!WindowCapture.OwnedBy(window,settings.CaptureWindowProcessId)||
                    !WindowCapture.TryBounds(window,out _)||!WindowCapture.TryTargetBounds(window,settings.CaptureWindowClientOnly,out bounds))return false;
                break;
        }
        return bounds.Width>0&&bounds.Height>0;
    }
    bool TryRecordingOverlayPreviewBounds(out Rectangle canvas,out Rectangle visible)
    {
        bool found=TryOverlayPreviewBounds(out visible);
        canvas=visible;
        // The encoder keeps the starting dimensions while the captured window moves or resizes.
        if(found&&TargetBusy&&settings.CaptureTarget=="Window")canvas.Size=settings.Area.Size;
        return found;
    }
}
