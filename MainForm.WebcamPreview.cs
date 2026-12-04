namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly WebcamLivePreview webcamLive=new();readonly System.Windows.Forms.Timer webcamLiveTimer=new(){Interval=66};
    string webcamLiveError="",webcamHotkeyState="";bool webcamPreviewHotkeyWanted;
    void InitializeWebcamLivePreview()
    {
        webcamLive.HiddenByUser=()=>{settings.WebcamShowPreview=false;};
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
        if(settings.WebcamShowPreview&&!TargetBusy&&!preparingRecording)webcamLive.Retry();
        RefreshWebcamLivePreview();
    }
    void RefreshWebcamLivePreview()
    {
        if(IsDisposed)return;
        if(session is IWebcamInputControl {WebcamFailure:not null}&&(session.Active||session.Finalizing))
        {
            webcamLive.HideFrame();
            return;
        }
        if(editingEncoderSettings||capturingKey)return;
        bool recording=TargetBusy||preparingRecording;
        bool enabled=settings.CaptureTarget!="Audio"&&((CheckBox)inputs["Webcam"]).Checked;
        webcamPreviewHotkeyWanted=enabled;string hotkeyState=$"{enabled}|{settings.WebcamPreviewKey}";
        if(!preview&&hotkeyState!=webcamHotkeyState){webcamHotkeyState=hotkeyState;RegisterKeys();}
        var snapshot=settings.Snapshot();bool hasTarget=TryOverlayPreviewBounds(out Rectangle capture);
        if(!recording)snapshot.Area=capture;else capture=new Rectangle(capture.Location,snapshot.Area.Size);
        try{webcamLive.Update(snapshot,capture,recording,enabled&&hasTarget&&settings.WebcamShowPreview);webcamLiveError="";}
        catch(Exception e){if(webcamLiveError!=e.Message){webcamLiveError=e.Message;SetStatus(L.T("webcam.livePreviewFailed",e.Message),showDialog:false,passive:true);}}
    }
    void ResolvePreviewShortcutConflicts(string previousWebcam,string previousMouse,string previousText="")
    {
        var displaced=new List<string>();string? firstDisplaced=null;
        foreach(var (key,previous) in new[]{("WebcamPreviewKey",previousWebcam),("MousePreviewKey",previousMouse)})
        {
            string value=GetShortcut(key);if(previous==value||string.IsNullOrWhiteSpace(value))continue;
            var selected=Native.ParseKey(value);
            foreach(string other in AllShortcutKeys)
            {
                if(other==key||string.IsNullOrWhiteSpace(GetShortcut(other))||Native.ParseKey(GetShortcut(other))!=selected)continue;
                SetShortcut(other,"");((HotkeyBox)inputs[other]).SetShortcut("");displaced.Add(ShortcutLabel(other));firstDisplaced??=other;
            }
        }
        foreach(var key in new[]{"WebcamPreviewKey","MousePreviewKey"})((HotkeyBox)inputs[key]).SetShortcut(GetShortcut(key));
        if(displaced.Count>0){MarkSettingsChanged();RefreshLocalShortcuts();pendingShortcutNotice=L.T("hotkeys.replaced","",string.Join(", ",displaced));pendingDisplacedShortcut=firstDisplaced;SetStatus(pendingShortcutNotice,showDialog:false,passive:true);if(IsHandleCreated)BeginInvoke(ShowShortcutNotice);}
    }
    // Kept for existing compatibility tests/callers.
    void ResolveWebcamPreviewShortcutConflicts(string previous)=>ResolvePreviewShortcutConflicts(previous,settings.MousePreviewKey);
}
