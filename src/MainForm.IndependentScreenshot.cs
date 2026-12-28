namespace FreedomSnapRec;
public sealed partial class MainForm
{
    sealed class FrozenOwner : IDisposable{internal FrozenDesktop? Value;public void Dispose(){Value?.Dispose();Value=null;}}
    FrozenSelectionForm? activePicker;
    internal Func<Rectangle,byte[]>? FrozenFrameSource;
    internal Action<string>? RegionStartupProbe;internal Action<FrozenSelectionForm>? RegionPickerCreated;
    internal Func<IntPtr> ForegroundWindowSource=WindowCapture.GetForegroundWindow;
    void RequestIndependentScreenshot(bool clientOnly)=>RequestIndependentScreenshotCore(clientOnly,false);
    void RequestRegionCropScreenshot()=>RequestIndependentScreenshotCore(false,false,true);
    void RequestActiveWindowScreenshot()=>RequestIndependentScreenshotCore(true,true);
    void RequestIndependentScreenshotCore(bool clientOnly,bool wholeWindow,bool cropBackground=false)
    {
        if(capturingScreenshot||!CanInvokeGlobalShortcut(clientOnly?wholeWindow?7:6:cropBackground?RegionCropShortcutId:5)||session?.Finalizing==true)return;
        ScreenshotTask=CaptureIndependentScreenshotAsync(clientOnly,wholeWindow,cropBackground);
    }
    async Task CaptureIndependentScreenshotAsync(bool clientOnly,bool wholeWindow,bool cropBackground)
    {
        Task<string>? saving=null;ScreenshotSaveQueue.Lease? lease=null;
        WindowShotCoverage? coverage=null;
        RegionStartupProbe?.Invoke("request-start");capturingScreenshot=true;RefreshScreenshotButton();
        try
        {
            var bounds=SystemInformation.VirtualScreen;
            var request=new ScreenshotRequest(bounds,IntPtr.Zero,"DesktopDuplication",B("ScreenshotCursor"),Path.GetFullPath(inputs["OutputFolder"].Text),settings.ScreenshotFormat,settings.ScreenshotQuality,settings.ScreenshotSubsampling,0,settings.ScreenshotPrefix,settings.ScreenshotDateFormat,settings.ScreenshotNumberDigits,settings.ScreenshotProcessingMode,settings.SequenceOnCollisionOnly);
            var kind=clientOnly?wholeWindow?CaptureNameKind.ActiveWindowFrame:CaptureNameKind.ActiveWindowClient:cropBackground?CaptureNameKind.RegionCrop:CaptureNameKind.Region;
            request=CaptureFileNames.Apply(request,settings,kind);
            FrozenDesktop? frozen=null;
            var frameSource=FrozenFrameSource;
            using var frozenOwner=new FrozenOwner();
            CaptureWindow? window=null;Rectangle selected=Rectangle.Empty;
            if(clientOnly)
            {
                IntPtr handle=ForegroundWindowSource();
                if(!WindowCapture.TryBounds(handle,out var whole))throw new InvalidOperationException(L.T("target.windowUnavailable"));
                window=new CaptureWindow(handle,"","",WindowCapture.ProcessId(handle),whole);
            }
            else
            {
                RegionStartupProbe?.Invoke("before-desktop-capture");
                bool cursorOnTop=request.Cursor&&settings.IncludeAreaWindowInScreenshots;
                using var pointer=cursorOnTop?ScreenshotCursorSnapshot.Capture():null;
                var desktopPixels=await Task.Run(()=>frameSource is null?ScreenshotService.SnapshotDesktop(bounds,request.Cursor&&!cursorOnTop):frameSource(bounds));
                IncludeScreenshotOverlays(bounds,desktopPixels);pointer?.Composite(bounds,desktopPixels);
                frozen=new FrozenDesktop(bounds,desktopPixels);frozenOwner.Value=frozen;RegionStartupProbe?.Invoke("frozen-desktop-ready");
                using var picker=new FrozenSelectionForm(frozen,settings,false,showBackgroundCropNotice:cropBackground);activePicker=picker;RegionStartupProbe?.Invoke("picker-created");RegionPickerCreated?.Invoke(picker);DialogResult result;
                try{result=await picker.ShowPassiveAsync();}finally{activePicker=null;}
                if(result!=DialogResult.OK){SetStatus(L.T(picker.CopiedColor?"picker.copied":picker.CopyColorFailed?"picker.copyFailed":"picker.cancelled"),showDialog:false,passive:true);return;}
                selected=picker.SelectedArea;
            }
            byte[] pixels;
            if(clientOnly)
            {
                var target=window!;
                if(!WindowCapture.OwnedBy(target.Handle,target.ProcessId)||!WindowCapture.TryBounds(target.Handle,out var whole))throw new InvalidOperationException(L.T("target.windowUnavailable"));
                // Resolve the foreground HWND before awaiting; whole-window capture keeps standard borders.
                var client=whole;if(!wholeWindow&&!WindowCapture.TryClientBounds(target.Handle,out client))throw new InvalidOperationException(L.T("target.windowUnavailable"));
                if(!whole.Contains(client))throw new InvalidOperationException(L.T("target.windowUnavailable"));
                var crop=ScreenshotService.RelativeClient(whole,client);
                coverage=new WindowShotCoverage();
                request=request with{Area=whole,Coverage=coverage,Window=target.Handle,WindowProcessId=target.ProcessId,
                    CaptureApi="WindowsGraphicsCapture",ClientCrop=wholeWindow?null:crop};
                var saveRequest=ScreenshotService.SnapshotWindowPadding(request with{Area=client,TrimActiveWindowPadding=true,ClientCrop=null});
                bool useFull=client==whole;
                long fullBytes=checked((long)whole.Width*whole.Height*4);
                long captureBytes=useFull?fullBytes:checked(fullBytes+(long)client.Width*client.Height*4);
                lease=ReserveScreenshot(Math.Max(captureBytes,ScreenshotSaveQueue.SaveBufferBytes(saveRequest)));if(lease is null)return;
                var full=await screenshotCapture.ReadAsync(request);
                pixels=useFull?full:ScreenshotService.Crop(full,whole.Size,crop);
                request=saveRequest;
            }
            else
            {
                request=request with{Area=selected,AutoCropColorTolerance=settings.AutoCropColorTolerance,AutoCropMinimumPercent=settings.AutoCropMinimumPercent,AutoCropBackground=cropBackground};
                lease=ReserveScreenshot(ScreenshotSaveQueue.SaveBufferBytes(request));if(lease is null)return;
                // SnapshotDesktop allocates a private array. A supplied frame may be reused by its owner.
                pixels=frozen!.PixelsForSave(selected,ownsPixels:frameSource is null);
            }
            frozenOwner.Dispose();frozen=null;
            saving=QueueScreenshotSave(lease!,request,pixels,kind);lease=null;
        }
        catch(Exception e){area.EndScreenshotFlash();SetStatus(e.Message,L.T("ui.105"),true);}
        finally{lease?.Dispose();activePicker=null;FinishScreenshotAcquisition();}
        if(saving is not null)await CompleteScreenshotSave(saving,coverage:coverage);
    }
}
