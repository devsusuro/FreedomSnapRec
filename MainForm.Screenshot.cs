namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly CameraButton screenshot=new();
    bool capturingScreenshot;
    bool? recordingStartAfterScreenshot;
    void FinishScreenshotAcquisition()
    {
        capturingScreenshot=false;
        if(IsDisposed||Disposing)return;
        RefreshScreenshotButton();
        if(recordingStartAfterScreenshot.HasValue)BeginInvoke((Action)StartAfterScreenshot);
    }
    void StartAfterScreenshot()
    {
        if(IsDisposed||Disposing||capturingScreenshot||recordingStartAfterScreenshot is not bool skipDelay)return;
        recordingStartAfterScreenshot=null;
        RecordingCommand(skipDelay,startOnly:true);
    }
    readonly ScreenshotCaptureWorker screenshotCapture=new();
    string? screenshotConfiguration;
    internal ScreenshotSaveQueue screenshotSaves=new();
    internal Func<ScreenshotRequest,byte[]>? ScreenshotFrameSource;
    internal Task? ScreenshotTask;
    void ObserveScreenshotConfiguration()
    {
        string key=$"{settings.ScreenshotProcessingMode}:{settings.CaptureTarget}:{settings.CaptureDisplay}:{settings.CaptureWindowHandle}:{settings.CaptureWindowClientOnly}:{area.CaptureArea}:{S("CaptureApi")}:{B("ScreenshotCursor")}";
        if(screenshotConfiguration!=key){bool changed=screenshotConfiguration is not null;screenshotConfiguration=key;if(changed)screenshotCapture.Invalidate();}
    }
    void RequestScreenshot()
    {
        if(settings.CaptureTarget=="GameWindow"){RequestDirectXScreenshot(!settings.GameWindowAutoDetect);return;}
        if(settings.CaptureTarget=="Webcam")return;
        if(capturingScreenshot||!CanInvokeGlobalShortcut(4)||session?.Finalizing==true)return;
        ScreenshotTask=CaptureScreenshotAsync();
    }
    ScreenshotSaveQueue.Lease? ReserveScreenshot(long bytes)
    {
        var lease=screenshotSaves.TryReserve(bytes,settings.ScreenshotQueueMemoryMB);
        if(lease is null)SetStatus(L.T("screenshot.queueFull",settings.ScreenshotQueueMemoryMB),showDialog:false,passive:true);
        return lease;
    }
    async Task CompleteScreenshotSave(Task<string> saving,string messageKey="screenshot.saved")
    {
        try
        {
            string path=await saving;
            if(IsDisposed)return;
            SetStatus(L.T(messageKey)+path,showDialog:false,passive:true);PlayScreenshotSound(path);
        }
        catch(Exception e){if(!IsDisposed)SetStatus(e.Message,L.T("ui.105"),true);}
    }
    void IncludeScreenshotOverlays(Rectangle bounds,byte[] pixels)
    {
        if(!settings.IncludeAreaWindowInScreenshots)return;
        area.IncludeInScreenshot(bounds,pixels);
        if(drawingController is { } drawing)
        {
            drawing.IncludeInkInScreenshot(bounds,pixels);
            ScreenshotService.CompositeWindow(drawing.Toolbar,bounds,pixels);
        }
    }
    async Task CaptureScreenshotAsync()
    {
        Task<string>? saving=null;ScreenshotSaveQueue.Lease? lease=null;
        capturingScreenshot=true;
        try
        {
            ResolveDynamicRecordingTarget();
            var request=ScreenshotService.Prepare(settings,area.CaptureArea,inputs["OutputFolder"].Text,B("ScreenshotCursor"),S("CaptureApi"));
            lease=ReserveScreenshot(ScreenshotSaveQueue.SaveBufferBytes(request));if(lease is null)return;
            RefreshScreenshotButton();SetStatus(L.T("screenshot.capturing"),showDialog:false);area.FlashScreenshot();
            bool cursorOnTop=request.Cursor&&request.Window==IntPtr.Zero&&settings.IncludeAreaWindowInScreenshots;
            using var pointer=cursorOnTop?ScreenshotCursorSnapshot.Capture():null;
            var acquisition=cursorOnTop?request with{Cursor=false}:request;
            var source=ScreenshotFrameSource;
            var pixels=source is null?await screenshotCapture.ReadAsync(acquisition,session?.Active==true):await Task.Run(()=>source(acquisition));
            if(request.Window==IntPtr.Zero)IncludeScreenshotOverlays(request.Area,pixels);
            pointer?.Composite(request.Area,pixels);
            saving=QueueScreenshotSave(lease,request,pixels);lease=null;
        }
        catch(Exception e){area.EndScreenshotFlash();SetStatus(e.Message,L.T("ui.105"),true);}
        finally{lease?.Dispose();FinishScreenshotAcquisition();}
        // Only image acquisition owns capturingScreenshot; older save completions must
        // never unlock a newer capture that is still reading its frame.
        if(saving is not null)await CompleteScreenshotSave(saving);
    }
    Task<string> QueueScreenshotSave(ScreenshotSaveQueue.Lease lease,ScreenshotRequest request,byte[] pixels,CaptureNameKind? kind=null)
    {
        var dialog=activeEncoderSettings;
        var draft=dialog?.ReadFileNameDraft();
        if(draft is null)return screenshotSaves.Enqueue(lease,request,pixels,DateTime.Now);

        var previous=EncoderSettingsForm.FileNameDraft.Current(settings);
        draft.Value.Apply(settings);
        Task<string> result;
        try
        {
            result=screenshotSaves.Enqueue(lease,CaptureFileNames.ApplyNames(request,settings,kind),pixels,DateTime.Now);
        }
        catch
        {
            previous.Apply(settings);
            throw;
        }
        dialog!.FileNamesApplied();
        MarkSettingsChanged();
        return result;
    }
    void RefreshScreenshotButton()
    {
        screenshot.Enabled=!capturingScreenshot&&session?.Finalizing!=true&&settings.CaptureTarget is not ("Audio" or "Webcam");RefreshAreaCaptionActions();
        languageSelector.Enabled=!capturingScreenshot&&session?.Active!=true&&session?.Finalizing!=true;
        screenshot.RefreshHint(settings.ScreenshotKey);
    }
    void SetToolbarWidth(int width)
    {
        if(controls.Width==width&&controls.MinimumSize==new Size(width,0)&&controls.MaximumSize==new Size(width,0))return;
        // Clear old constraints before assigning a larger width; otherwise Width is clamped to the compact maximum.
        controls.MinimumSize=Size.Empty;controls.MaximumSize=Size.Empty;
        controls.Width=width;controls.MinimumSize=new Size(width,0);controls.MaximumSize=new Size(width,0);
    }
    bool toolbarSizeDeferred;
    int ExpandedMinimumWidth=>Math.Max(570+panel.Padding.Horizontal+SystemInformation.VerticalScrollBarWidth,controls.Width+controls.Margin.Horizontal+bottom.Padding.Horizontal)+SizeFromClientSize(Size.Empty).Width;
    void ArrangeToolbar()
    {
        bool active=session?.Active==true||session?.Finalizing==true;
        timeSlot.Width=active?36+targetButton.Width+targetButton.Margin.Horizontal:36;
        infoButton.Margin=new Padding(2);
        foreach(var key in new[]{"SystemAudio","Microphone","Webcam","Cursor","TextOverlay","Drawing"})inputs[key].Margin=new Padding(1,3,1,3);
        delayButton.Visible=RecordingCountdownEnabled;
        int buttonWidth=new Control[]{timeSlot,record,pauseHost,screenshot,fpsButton,inputs["SystemAudio"],inputs["Microphone"],inputs["Webcam"],inputs["Cursor"],inputs["TextOverlay"],inputs["Drawing"]}.Sum(c=>c.Width+c.Margin.Horizontal)+(active?0:targetButton.Width+targetButton.Margin.Horizontal);
        if(RecordingCountdownEnabled)buttonWidth+=delayButton.Width+delayButton.Margin.Horizontal;
        SetToolbarWidth(compact?controls.Padding.Horizontal+buttonWidth:Math.Max(570,controls.Padding.Horizontal+buttonWidth));
        if(WindowState!=FormWindowState.Normal)toolbarSizeDeferred=true;
        else if(!compact)
        {
            int minimum=ExpandedMinimumWidth;
            if(MinimumSize!=new Size(minimum,420))MinimumSize=new Size(minimum,420);
            if(Width<minimum)Width=minimum;
            expandedSize=new Size(Math.Max(expandedSize.Width,minimum),expandedSize.Height);
        }
        RefreshScreenshotButton();
    }
}
