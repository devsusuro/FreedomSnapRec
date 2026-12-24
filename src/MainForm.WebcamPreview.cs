namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly WebcamLivePreview webcamLive=new();readonly System.Windows.Forms.Timer webcamLiveTimer=new(){Interval=66};
    string webcamLiveError="";string? webcamErrorStatus;
    (bool Enabled,string Key) webcamHotkeyState;bool webcamPreviewHotkeyWanted;
    bool webcamPreviewRetried,webcamPreviewRetryAfterNotification;
    void RememberSettingsWebcamRelease(string deviceId,Task release)=>webcamLive.RememberRelease(deviceId,release);
    Task PendingSettingsWebcamRelease(string deviceId)=>webcamLive.PendingRelease(deviceId);
    void ReleaseUnusedRecordingWebcam()
    {
        if(editingEncoderSettings||!settings.WebcamShowPreview||!B("Webcam")||NoRecording||settings.CaptureTarget=="Audio")
            webcamLive.Suspend(wait:false);
    }
    void InitializeWebcamLivePreview()
    {
        webcamLive.OverlayShown=_=>ArrangeOverlayPreviewOrder();
        webcamLive.HiddenByUser=()=>
        {
            settings.WebcamShowPreview=false;
            RefreshPendingSettings();
        };
        webcamLiveTimer.Tick+=(_,_)=>RefreshWebcamLivePreview();if(!preview)Shown+=(_,_)=>webcamLiveTimer.Start();
        Disposed+=(_,_)=>{webcamLiveTimer.Dispose();webcamLive.Dispose();};
    }
    void ToggleWebcamLivePreview()
    {
        settings.WebcamShowPreview=!settings.WebcamShowPreview;
        settings.TextOverlayShowPreview=settings.WebcamShowPreview;
        if(activeEncoderSettings is {IsDisposed:false} dialog)
        {
            dialog.WebcamDisplay.Checked=settings.WebcamShowPreview;
            dialog.TextShowPreview.Checked=settings.TextOverlayShowPreview;
        }
        RefreshPendingSettings();RefreshTextPreview();
        if(settings.WebcamShowPreview&&!TargetBusy&&!preparingRecording)RestartWebcamPreview();
        RefreshWebcamLivePreview();
    }
    void RestartWebcamPreview()
    {
        ++previewCatalogRevision;
        previewCheckPending=previewCheckWhenIdle=false;
        webcamPreviewRetried=webcamPreviewRetryAfterNotification=false;
        webcamLive.Retry();
    }
    Rectangle WebcamPreviewCaptureBounds(Rectangle bounds)=>settings.CaptureTarget is "Window" or "GameWindow"
        ?WindowCapture.RecordingBounds(bounds):bounds;
    void RefreshWebcamLivePreview()
    {
        if(IsDisposed)return;
        if(session is IWebcamInputControl {WebcamFailure:not null}&&(session.Active||session.Finalizing))
        {
            // OFF after a failed recording start can leave a previous preview running.
            if(!B("Webcam"))webcamLive.ReleaseUnusedPreview();
            webcamLive.HideFrame();
            return;
        }
        if(editingEncoderSettings||capturingKey||preparingRecording)return;
        bool recording=TargetBusy;
        if(!recording&&previewCheckWhenIdle)
        {
            previewCheckWhenIdle=false;
            DetectWebcam();
        }
        bool enabled=!NoRecording&&settings.CaptureTarget!="Audio"&&((CheckBox)inputs["Webcam"]).Checked;
        webcamPreviewHotkeyWanted=enabled;var hotkeyState=(enabled,settings.WebcamPreviewKey);
        if(!preview&&hotkeyState!=webcamHotkeyState){webcamHotkeyState=hotkeyState;RegisterKeys();}
        if(!enabled||!settings.WebcamShowPreview){webcamLive.HidePreview(recording);webcamLiveError="";return;}
        if(!PendingSettingsWebcamRelease(settings.WebcamDevice).IsCompleted)return;
        var snapshot=settings.Snapshot();bool hasTarget=TryRecordingOverlayPreviewBounds(out Rectangle capture,out Rectangle visible);
        if(!recording)
        {
            capture=WebcamPreviewCaptureBounds(capture);
            snapshot.Area=capture;
            snapshot.Fps=N("Fps");
        }
        else capture.Size=snapshot.Area.Size;
        if(!recording||settings.CaptureTarget!="Window")visible=capture;
        try
        {
            if(webcamLive.UpdateClipped(snapshot,capture,visible,recording,hasTarget))
            {
                if(webcamErrorStatus is not null&&!recording&&recordingWarning is null&&!statusRecordingResult&&
                    ReferenceEquals(statusDetails,webcamErrorStatus))
                    SetStatus(L.T("ui.002"),showDialog:false);
                webcamErrorStatus=null;
                webcamLiveError="";
                webcamPreviewRetried=webcamPreviewRetryAfterNotification=false;
            }
        }
        catch(Exception e)
        {
            if(webcamLiveError!=e.Message)
            {
                webcamLiveError=e.Message;
                webcamErrorStatus=L.T("webcam.livePreviewFailed",e.Message);
                SetStatus(webcamErrorStatus,showDialog:false);
            }
            // A driver can report the failure after Windows has processed the reconnect.
            if(!recording&&(webcamPreviewRetryAfterNotification||!webcamPreviewRetried)&&
                webcamLive.RetryFailedInput(requirePriorFrame:!webcamPreviewRetryAfterNotification))
            {
                webcamPreviewRetried=true;
                webcamPreviewRetryAfterNotification=false;
            }
        }
    }
    void UpdateSettingsShortcuts(string[] conflicts,string[] draftConflicts)
    {
        foreach(var key in new[]{"WebcamPreviewKey","MousePreviewKey"})((HotkeyBox)inputs[key]).SetShortcut(GetShortcut(key));
        RefreshLocalShortcuts();
        if(conflicts.Length==0&&draftConflicts.Length==0)return;
        QueueShortcutConflict(conflicts,draftConflicts);
        if(IsHandleCreated)BeginInvoke(ShowShortcutNotice);
    }
}
