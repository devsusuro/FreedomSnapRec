namespace FreedomSnapRec;
public sealed partial class MainForm
{
    bool changingLiveAudio;
    bool WebcamStartupOptionsLocked=>preparingRecording&&recordingCompletionPending&&session is WebcamOnlySession;
    IRecordingSession? changingCursorSession;
    async void SourceToggleChanged(string key)
    {
        if(changingLiveAudio||changingLanguage)return;
        if(WebcamStartupOptionsLocked&&key is "SystemAudio" or "Microphone")
        {
            changingLiveAudio=true;
            try{((CheckBox)inputs[key]).Checked=key=="Microphone"?settings.Microphone:settings.SystemAudio;}
            finally{changingLiveAudio=false;}
            return;
        }
        if(key=="Cursor"&&session?.Active==true&&!session.Finalizing)
        {
            var toggle=(CheckBox)inputs[key];
            var target=session;
            if(changingCursorSession==target)return;
            bool requested=toggle.Checked;
            changingCursorSession=target;toggle.Enabled=false;
            try
            {
                if(target is not ICursorCaptureControl cursor)throw new InvalidOperationException(L.T("cursor.unavailable"));
                await cursor.SetCursorCaptureAsync(requested);
            }
            catch(Exception error)
            {
                if(IsDisposed||Disposing||session!=target)return;
                changingLiveAudio=true;try{toggle.Checked=!requested;}finally{changingLiveAudio=false;}
                SetStatus(error.Message,showDialog:false,passive:true);
            }
            finally{if(changingCursorSession==target)changingCursorSession=null;}
            if(IsDisposed||Disposing||session!=target)return;
        }
        if(key is "SystemAudio" or "Microphone"&&session?.Active==true&&!session.Finalizing)
        {
            var toggle=(CheckBox)inputs[key];
            try
            {
                if(session is not IAudioInputControl audio)throw new InvalidOperationException(L.T("audio.toggleUnavailable"));
                audio.SetAudioInput(key=="Microphone",toggle.Checked);
            }
            catch(Exception error)
            {
                changingLiveAudio=true;try{toggle.Checked=!toggle.Checked;}finally{changingLiveAudio=false;}
                SetStatus(error.Message,showDialog:false,passive:true);
            }
        }
        UpdateTargetControls();
    }
    void RefreshLiveAudioControls()
    {
        bool active=session?.Active==true,saving=session?.Finalizing==true;
        foreach(string key in new[]{"SystemAudio","Microphone"})
        {
            var toggle=(SourceToggle)inputs[key];
            bool available=session is IAudioInputControl audio&&audio.CanSetAudioInput(key=="Microphone");
            toggle.Enabled=!NoRecording&&!WebcamStartupOptionsLocked&&!saving&&(!active||available);
            toggle.DetailHint=active?L.T(available?"audio.toggleLiveHint":"audio.toggleUnavailable"):null;
            toggle.RefreshLanguage();
        }
        var cursorToggle=(SourceToggle)inputs["Cursor"];
        bool cursorAvailable=session is ICursorCaptureControl cursor&&cursor.CanSetCursorCapture;
        cursorToggle.Enabled=!saving&&settings.CaptureTarget is not ("NoRecording" or "Audio" or "Webcam")&&(!active||cursorAvailable&&changingCursorSession!=session);
        cursorToggle.DetailHint=active?L.T(cursorAvailable?"cursor.liveHint":"cursor.unavailable"):null;
        if(settings.CaptureApi=="DesktopDuplication"&&settings.CaptureTarget is not ("Window" or "GameWindow" or "Audio" or "Webcam"))
            cursorToggle.DetailHint=string.IsNullOrEmpty(cursorToggle.DetailHint)?L.T("cursor.dxgiEmbedded"):
                cursorToggle.DetailHint+"\r\n"+L.T("cursor.dxgiEmbedded");
        cursorToggle.RefreshLanguage();
        fpsButton.Enabled=!WebcamStartupOptionsLocked;
        RefreshGainControls();RefreshWebcamButton();RefreshTextButton();RefreshDrawingButton();
    }
}
