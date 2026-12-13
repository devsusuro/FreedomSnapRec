namespace FreedomSnapRec;
public sealed partial class MainForm
{
    const int FullScreenScreenshotShortcutId=31;
    internal Func<Rectangle> FullScreenBoundsSource=()=>Screen.FromPoint(Cursor.Position).Bounds;
    void RequestFullScreenScreenshot()
    {
        if(capturingScreenshot||!CanInvokeGlobalShortcut(FullScreenScreenshotShortcutId)||session?.Finalizing==true)return;
        var bounds=FullScreenBoundsSource();ScreenshotTask=CaptureFullScreenScreenshotAsync(bounds);
    }
    async Task CaptureFullScreenScreenshotAsync(Rectangle bounds)
    {
        capturingScreenshot=true;RefreshScreenshotButton();ScreenshotSaveQueue.Lease? lease=null;Task<string>? saving=null;
        try{
            var snapshot=settings.Snapshot();bool cursor=B("ScreenshotCursor");
            var request=new ScreenshotRequest(bounds,IntPtr.Zero,"DesktopDuplication",cursor,Path.GetFullPath(inputs["OutputFolder"].Text),snapshot.ScreenshotFormat,snapshot.ScreenshotQuality,snapshot.ScreenshotSubsampling,0,snapshot.ScreenshotPrefix,snapshot.ScreenshotDateFormat,snapshot.ScreenshotNumberDigits,snapshot.ScreenshotProcessingMode,snapshot.SequenceOnCollisionOnly);
            request=CaptureFileNames.Apply(request,snapshot,CaptureNameKind.FullScreen);
            lease=ReserveScreenshot(ScreenshotSaveQueue.SaveBufferBytes(request));if(lease is null)return;
            SetStatus(L.T("screenshot.capturing"),showDialog:false);
            bool cursorOnTop=cursor&&snapshot.IncludeAreaWindowInScreenshots;using var pointer=cursorOnTop?ScreenshotCursorSnapshot.Capture():null;
            var source=ScreenshotFrameSource;
            var pixels=source is null?await screenshotCapture.ReadAsync(cursorOnTop?request with{Cursor=false}:request,session?.Active==true):await Task.Run(()=>source(request));
            IncludeScreenshotOverlays(bounds,pixels);pointer?.Composite(bounds,pixels);
            saving=QueueScreenshotSave(lease,request,pixels,CaptureNameKind.FullScreen);lease=null;
        }catch(Exception e){if(!IsDisposed&&!Disposing)SetStatus(e.Message,L.T("ui.105"),true);}
        finally{lease?.Dispose();FinishScreenshotAcquisition();}
        if(saving is not null)await CompleteScreenshotSave(saving);
    }
}
