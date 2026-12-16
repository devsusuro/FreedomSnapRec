namespace FreedomSnapRec;
public sealed partial class MainForm
{
    const int DirectXScreenshotShortcutId=30;
    readonly CancellationTokenSource dxScreenshotLifetime=new();
    internal Func<Settings,Func<long,bool>,CancellationToken,DirectXImage>? DirectXFrameSource;
    bool CanParallelizeScreenshot=>!RecordingSettingsLocked&&!recordingDelayTimer.Enabled&&
        !recordingStartAfterScreenshot.HasValue&&screenshotSaves.PendingCount==0;
    void RequestDirectXScreenshot(bool selectedTarget=false)
    {
        if(capturingScreenshot||!CanInvokeGlobalShortcut(DirectXScreenshotShortcutId)||session?.Finalizing==true)return;
        selectedTarget|=settings.CaptureTarget=="GameWindow"&&!settings.GameWindowAutoDetect;
        var snapshot=settings.Snapshot();
        if(!selectedTarget)
        {
            var foreground=ForegroundWindowSource();
            // Pressing the toolbar after selecting a game retains that target.
            if(foreground!=IntPtr.Zero&&WindowCapture.ProcessId(foreground)!=Environment.ProcessId)
            {
                var target=WindowCapture.Describe(foreground,readTitle:false);
                if(target is null){SetStatus(L.T("target.windowUnavailable"),showDialog:false);return;}
                snapshot.CaptureWindowHandle=target.Handle.ToInt64();snapshot.CaptureWindowProcessId=target.ProcessId;
            }
            else if(settings.CaptureTarget!="GameWindow"){SetStatus(L.T("screenshot.dxNoTarget"),showDialog:false);return;}
        }
        ScreenshotTask=CaptureDirectXScreenshotAsync(snapshot);
    }
    async Task CaptureDirectXScreenshotAsync(Settings snapshot)
    {
        capturingScreenshot=true;RefreshScreenshotButton();ScreenshotSaveQueue.Lease? lease=null;Task<string>? saving=null;bool usedWindowCapture=false;
        WindowShotCoverage? coverage=null;
        try
        {
            using var timing=GameConnectionTiming.Enter();
            string folder=Path.GetFullPath(inputs["OutputFolder"].Text);bool cursor=B("ScreenshotCursor");
            using var pointer=cursor?ScreenshotCursorSnapshot.Capture():null;
            SetStatus(L.T("screenshot.capturing"),showDialog:false);
            if(autoGameProbe is {IsCompleted:false} probe)await probe.WaitAsync(TimeSpan.FromMilliseconds(GameConnectionTiming.RequireRemaining()));
            GameConnectionTiming.RequireRemaining();
            dxScreenshotLifetime.Token.ThrowIfCancellationRequested();
            bool ReserveCaptureBytes(long bytes)=>lease is { } existing
                ?screenshotSaves.TryGrow(existing,bytes,snapshot.ScreenshotQueueMemoryMB)
                :(lease=screenshotSaves.TryReserve(bytes,snapshot.ScreenshotQueueMemoryMB)) is not null;
            // Decide on the UI thread before reserving this image. REC waits for acquisition.
            bool parallel=CanParallelizeScreenshot;
            var source=DirectXFrameSource;
            var image=await Task.Run(()=>source is null
                ?DirectXScreenshot.Read(snapshot,ReserveCaptureBytes,dxScreenshotLifetime.Token,parallel)
                :source(snapshot,ReserveCaptureBytes,dxScreenshotLifetime.Token));
            if(IsDisposed||Disposing)return;
            usedWindowCapture=image.UsedWindowCapture;
            pointer?.CompositeScaled(image.DisplayBounds,image.Bounds.Size,image.Pixels);
            var request=new ScreenshotRequest(image.Bounds,new IntPtr(snapshot.CaptureWindowHandle),"DirectX",cursor,folder,snapshot.ScreenshotFormat,snapshot.ScreenshotQuality,snapshot.ScreenshotSubsampling,snapshot.CaptureWindowProcessId,snapshot.ScreenshotPrefix,snapshot.ScreenshotDateFormat,snapshot.ScreenshotNumberDigits,snapshot.ScreenshotProcessingMode,snapshot.SequenceOnCollisionOnly);
            request=CaptureFileNames.Apply(request,snapshot,CaptureNameKind.DirectXScreenshot);
            if(usedWindowCapture)
            {
                coverage=new WindowShotCoverage{UsedPrintWindowFallback=image.UsedPrintWindowFallback};
                request=request with{Coverage=coverage};
            }
            saving=QueueScreenshotSave(lease!,request,image.Pixels,CaptureNameKind.DirectXScreenshot);lease=null;
        }
        catch(OperationCanceledException)when(dxScreenshotLifetime.IsCancellationRequested){}
        catch(TimeoutException){if(!IsDisposed&&!Disposing)SetStatus(L.T("capture.game.connectTimeout")+GameConnectionDiagnostics.Describe(snapshot.CaptureWindowProcessId),L.T("ui.105"),forceDialog:true);}
        catch(Exception e){if(!IsDisposed&&!Disposing)SetStatus(e.Message,L.T("ui.105"),forceDialog:true);}
        finally{lease?.Dispose();FinishScreenshotAcquisition();}
        if(saving is not null)await CompleteScreenshotSave(saving,usedWindowCapture?"screenshot.savedViaWindow":"screenshot.saved",coverage);
    }
}
