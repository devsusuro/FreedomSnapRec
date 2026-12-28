using System.Runtime.InteropServices;
namespace FreedomSnapRec;
public sealed partial class MainForm
{
    Button? advancedEncodingButton;
    Form? openEncodingOptionsDialog;
    AdvancedRecordingDraft? advancedRecordingDraft;
    bool advancedWarmupReady,advancedWarmupRunning;
    AdvancedOptionWarmup.Target? advancedWarmupTarget;
    Queue<AdvancedOptionWarmup.Work> pendingAdvancedChecks=new();

    void QueueAdvancedOptionWarmup()
    {
        if(!advancedWarmupReady||IsDisposed||Disposing)return;
        if(NoRecording||settings.CaptureTarget is "Audio" or "Webcam"||EffectiveMode=="소리만")
        {
            advancedWarmupTarget=null;
            pendingAdvancedChecks.Clear();
            return;
        }
        var target=AdvancedOptionWarmup.Identify(SelectedEncoderSettings());
        if(advancedWarmupTarget==target)return;
        pendingAdvancedChecks.Clear();
        var discovery=ffv1GpuDiscovery;
        if(target.Codec=="FFV1"&&discovery?.IsCompletedSuccessfully!=true)return;

        var current=AdvancedEncodingSettings(useSavedQuality:true);
        var cards=GpuInventory.Detection.Result.Adapters.Where(adapter=>adapter.Encoder.Length>0);
        var devices=target.Codec=="FFV1"?discovery!.Result:[];
        pendingAdvancedChecks=AdvancedOptionWarmup.Build(current,cards,devices,
            device=>CheckFfv1DeviceAsync(discovery!,current,device));
        advancedWarmupTarget=target;
        if(!advancedWarmupRunning&&pendingAdvancedChecks.Count>0)_=RunAdvancedOptionWarmupAsync();
    }

    async Task RunAdvancedOptionWarmupAsync()
    {
        advancedWarmupRunning=true;
        try
        {
            await Task.Yield();
            while(!IsDisposed&&!Disposing&&pendingAdvancedChecks.Count>0)
            {
                if(TargetBusy||preparingRecording||advancedEncodingDialogOpen)
                {
                    await Task.Delay(250);
                    continue;
                }
                // Selection changes replace the queue. Keep the in-flight check
                // shared with dialogs and take the next item from the new queue.
                var next=pendingAdvancedChecks.Dequeue();
                try{await next.Check();}
                catch(Exception error){System.Diagnostics.Debug.WriteLine(error);}
            }
        }
        finally{advancedWarmupRunning=false;}
    }

    void InitializeAdvancedEncodingButton()
    {
        advancedEncodingButton=new Button{Text=L.T("advanced.button"),AutoSize=false,Size=new Size(120,38)};
        advancedEncodingButton.Click+=(_,_)=>Try(OpenAdvancedEncoding);
        encodingOptionsPanel!.Controls.Add(advancedEncodingButton);
        advancedEncodingButton.BringToFront();
    }
    void RefreshAdvancedEncodingButton()
    {
        if(advancedEncodingButton is null)return;
        bool video=settings.CaptureTarget is not ("NoRecording" or "Audio" or "Webcam");
        advancedEncodingButton.Visible=!NoRecording&&settings.CaptureTarget!="Webcam";audioModeNotice.Visible=!video;
        advancedEncodingButton.Enabled=!TargetBusy&&video&&S("Codec") is "H264" or "HEVC" or "AV1" or "FFV1" or "VP9" or "UtVideo";
        advancedEncodingButton.Text=L.T("advanced.button");
        advancedEncodingButton.Width=Math.Max(120,TextRenderer.MeasureText(advancedEncodingButton.Text,advancedEncodingButton.Font).Width+20);
        RefreshAudioModeNoticeLayout();
    }
    Settings SelectedEncoderSettings()
    {
        var copy=settings.Snapshot();copy.Codec=S("Codec");copy.Container=S("Container");copy.EncodingMode=direct.Checked?"Direct":"Automatic";
        copy.CaptureApi=S("CaptureApi");
        ReadDirectEncoder(copy);copy.H264SoftwareEncoder=SelectedH264Software;copy.H265SoftwareEncoder=SelectedH265Software;copy.Av1SoftwareEncoder=SelectedAv1Software;
        copy.VideoLossless=videoLosslessRequested;
        return copy;
    }
    internal Settings AdvancedEncodingSettings()=>AdvancedEncodingSettings(useSavedQuality:false);

    Settings AdvancedEncodingSettings(bool useSavedQuality)
    {
        var copy=SelectedEncoderSettings();copy.Hardware=B("Hardware");copy.Mode=EffectiveMode;copy.Fps=N("Fps");
        if(!LosslessOptions.UsesVideoLossless(copy))
        {
            if(TryMainQuality(out int quality))copy.Quality=quality;
            else if(!useSavedQuality)throw new InvalidOperationException(L.T("quality.invalid"));
        }
        copy.KeyframeInterval=((NumericUpDown)inputs["KeyframeInterval"]).Value;copy.KeyframeUnit=S("KeyframeUnit");copy.FixedFps=B("FixedFps");copy.QpMode=S("QpMode");copy.Area=AdvancedCheckArea(copy);
        return copy;
    }
    // Option checks must use the recorded size, not a leftover rectangle from another target.
    // An unknown or later-resolved size uses a neutral one that meets every encoder's alignment
    // and minimum; recording start checks the actual size again.
    Rectangle AdvancedCheckArea(Settings target)
    {
        var neutral=new Rectangle(0,0,1280,720);
        return target.CaptureTarget switch
        {
            "Display"=>Screen.AllScreens.FirstOrDefault(screen=>screen.DeviceName==target.CaptureDisplay)?.Bounds??neutral,
            "Window"=>WindowCapture.TrySelectedBounds(target,out var bounds)?WindowCapture.RecordingBounds(bounds):neutral,
            "GameWindow"=>neutral,
            _=>area.CaptureArea
        };
    }
    [DllImport("user32.dll")]
    static extern bool EnableWindow(IntPtr window,bool enable);
    [DllImport("user32.dll")]
    static extern bool IsChild(IntPtr parent,IntPtr window);

    DialogResult ShowAdvancedEncodingDialog(Form dialog,string? searchTitle=null)
    {
        var context=GetEncodingDialogContext();
        if(searchTitle is not null)EncoderSettingsForm.RevealEncodingSearchResult(dialog,searchTitle);
        dialog.Shown+=(_,_)=>
        {
            // WinForms disables the other thread windows when entering this modal loop.
            EnableWindow(Handle,true);
            if(area.IsHandleCreated)EnableWindow(area.Handle,true);
            if(activeEncoderSettings is {IsDisposed:false,IsHandleCreated:true} settingsWindow)
                EnableWindow(settingsWindow.Handle,true);
        };
        // QP uses this owner-input policy too, but has its own preview/commit logic.
        // Prepare everything that can throw before locking the owner, and always
        // release the lock if entering or running the modal loop fails.
        using var draft=AdvancedRecordingDraft.IsAdvancedForm(dialog)?new AdvancedRecordingDraft(dialog):null;
        ApplyAuxiliaryTheme(dialog);
        DialogResult result;
        try
        {
            advancedEncodingDialogOpen=true;openEncodingOptionsDialog=dialog;advancedRecordingDraft=draft;
            result=dialog.ShowDialog(this);
        }
        finally
        {
            advancedRecordingDraft=null;openEncodingOptionsDialog=null;advancedEncodingDialogOpen=false;
            if(!IsDisposed&&!Disposing&&IsHandleCreated)EnableWindow(Handle,true);
        }

        if(result!=DialogResult.OK||IsDisposed||closingMain)return DialogResult.Cancel;
        if(context==GetEncodingDialogContext())
        {
            if(draft is not null)
            {
                AdvancedRecordingDraft.Copy(draft.Read(),settings);MarkSettingsChanged();
                activeEncoderSettings?.HdrPlusTiming.UpdateShared(settings.Hdr10PlusTiming);
                if(!TargetBusy){UpdateEncoderChoice();PollEncoderPreflight(immediate:true);}
            }
            return DialogResult.OK;
        }
        HelpService.ShowText(activeEncoderSettings is {IsDisposed:false} open?open:this,
            dialog.Text,L.T("settings.encodingContextChanged"));
        return DialogResult.Cancel;
    }

    sealed record EncodingDialogContext(string Target,string Container,string Codec,string Mode,string Encoder,string Device,
        string Software,string CaptureApi,string ToolsFolder);

    EncodingDialogContext GetEncodingDialogContext()
    {
        var config=SelectedEncoderSettings();
        string mode=settings.ShowWindowsAutomaticEncoding?config.EncodingMode:"Direct";
        string software=config.Codec switch
        {
            "H264"=>config.H264SoftwareEncoder,
            "HEVC"=>config.H265SoftwareEncoder,
            "AV1"=>config.Av1SoftwareEncoder,
            _=>""
        };
        return new(config.CaptureTarget,config.Container,config.Codec,mode,config.DirectEncoder,config.DirectGpuDevice,
            software,
            config.CaptureApi,config.ToolsFolder);
    }

    bool MainWindowMoveOnly=>advancedEncodingDialogOpen||recoveryDialogOpen;

    bool FilterMoveOnlyOwnerInput(ref Message message)
    {
        const int keyFirst=0x0100,keyLast=0x0109,contextMenu=0x007B,mouseFirst=0x0200,mouseLast=0x020E;
        if(!MainWindowMoveOnly||!IsHandleCreated)return false;
        if(message.Msg is not (>=keyFirst and <=keyLast or >=mouseFirst and <=mouseLast or contextMenu))return false;
        return message.HWnd==Handle||IsChild(Handle,message.HWnd);
    }

    bool HandleMoveOnlyOwnerMessage(ref Message message)
    {
        const int hitTest=0x0084,caption=2,border=18,mouseActivate=0x0021,noActivate=3;
        const int systemCommand=0x0112,move=0xF010,contextMenu=0x007B;
        if(!MainWindowMoveOnly)return false;
        switch(message.Msg)
        {
            case hitTest:
                base.WndProc(ref message);
                if(message.Result!=(IntPtr)caption)message.Result=(IntPtr)border;
                return true;
            case mouseActivate:
                message.Result=(IntPtr)noActivate;
                return true;
            case systemCommand:
                return (message.WParam.ToInt64()&0xFFF0)!=move;
            case contextMenu:
                return true;
            default:
                return false;
        }
    }

    void OpenAdvancedEncoding()=>OpenAdvancedEncodingAt(null);

    void OpenAdvancedEncodingAt(string? searchTitle)
    {
        if(TargetBusy||S("Codec") is not ("H264" or "HEVC" or "AV1" or "FFV1" or "VP9" or "UtVideo"))return;
        using Form dialog=S("Codec") switch
        {
            "VP9" or "UtVideo"=>new AdditionalSoftwareForm(AdvancedEncodingSettings()),
            "FFV1"=>new Ffv1AdvancedForm(AdvancedEncodingSettings()),
            "AV1"=>new Av1AdvancedForm(AdvancedEncodingSettings()),
            "HEVC"=>new H265AdvancedForm(AdvancedEncodingSettings()),
            _=>new H264AdvancedForm(AdvancedEncodingSettings())
        };
        ShowAdvancedEncodingDialog(dialog,searchTitle);
    }
}
