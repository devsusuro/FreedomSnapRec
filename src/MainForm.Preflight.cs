using System.Diagnostics;
namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly System.Windows.Forms.Timer preflightTimer=new(){Interval=200};
    internal EncoderPreflight preflight=EncoderPreflight.Shared;
    string? pendingPreflightKey,submittedPreflightKey,lastPolledSettings;
    long preflightChangedAt,nextLibraryPoll;
    Task<EncoderPreflight.Prepared>? warmingEncoder;
    void InitializeEncoderPreflight()
    {
        Disposed+=(s,e)=>preflightTimer.Dispose();
        if(preview)return;
        Shown+=(s,e)=>{PollEncoderPreflight(immediate:true);preflightTimer.Start();};
        preflightTimer.Tick+=(s,e)=>PollEncoderPreflight();
    }
    // Read only encoder-related UI values. Do not save INI, register keys, open audio,
    // or mutate capture settings merely to warm an encoder.
    internal Settings? PreflightSettings()
    {
        if(NoRecording)return null;
        if((HevcHdrActive(((EncoderChoice)((ComboBox)inputs["DirectEncoder"]).SelectedItem!).Id)||settings.Vp9Hdr&&S("Codec")=="VP9"||settings.Av1Hdr&&S("Codec")=="AV1"&&((EncoderChoice)((ComboBox)inputs["DirectEncoder"]).SelectedItem!).Id is "CPU" or "AMD" or "NVIDIA")||settings.CaptureTarget=="Webcam"||TargetBusy||editingEncoderSettings||changingLanguage||!direct.Checked||EffectiveMode=="소리만")return null;
        if(WaitingForDirectGpu||FailedFfv1Device)return null;
        var copy=settings.Snapshot();copy.EncodingMode="Direct";copy.Mode=EffectiveMode;
        copy.Container=S("Container");copy.Codec=S("Codec");ReadDirectEncoder(copy);
        if(HdrFfv1Options.Enabled(copy)||Ffv1VulkanOptions.Uses(copy)&&copy.Ffv1VulkanDevice.Length>0&&ffv1GpuDiscovery?.IsCompletedSuccessfully!=true)return null;
        copy.H264SoftwareEncoder=SelectedH264Software;copy.H265SoftwareEncoder=SelectedH265Software;copy.Av1SoftwareEncoder=SelectedAv1Software;copy.Fps=N("Fps");
        copy.VideoLossless=videoLosslessRequested;
        if(HdrH264Options.Enabled(copy))return null;
        if(!LosslessOptions.IsLossless(copy.Codec)&&!LosslessOptions.UsesVideoLossless(copy))
        {if(!TryMainQuality(out var quality))return null;copy.Quality=quality;}
        copy.QpMode=S("QpMode");copy.KeyframeInterval=((NumericUpDown)inputs["KeyframeInterval"]).Value;copy.KeyframeUnit=S("KeyframeUnit");
        copy.FixedFps=B("FixedFps");
        if(copy.CaptureTarget=="Rectangle")copy.Area=area.CaptureArea;
        else if(copy.CaptureTarget=="Display")copy.Area=(Screen.AllScreens.FirstOrDefault(x=>x.DeviceName==copy.CaptureDisplay)??throw new InvalidOperationException()).Bounds;
        else if(copy.CaptureTarget=="Window")
        {
            if(!WindowCapture.TrySelectedBounds(copy,out var bounds))return null;
            copy.Area=WindowCapture.RecordingBounds(bounds);
        }
        else if(copy.CaptureTarget=="GameWindow"&&copy.CaptureWindowHandle!=0&&!WindowCapture.TrySelectedBounds(copy,out _))return null;
        if(copy.Area.Width<2||copy.Area.Height<2||copy.Area.Width%2!=0||copy.Area.Height%2!=0)return null;
        return copy;
    }
    internal void PollEncoderPreflight(bool immediate=false)
    {
        if(IsDisposed)return;
        try
        {
            PollX265Availability();
            if(softwareHevcSelectable && !(kvazaarH265.Checked?kvazaarH265:x265H265).Enabled)return;
            var snapshot=PreflightSettings();if(snapshot is null){pendingPreflightKey=null;return;}
            string key=EncoderPreflight.Identity(snapshot,false);long now=Stopwatch.GetTimestamp();
            if(key!=pendingPreflightKey){pendingPreflightKey=key;preflightChangedAt=now;if(!immediate)return;}
            if(!immediate&&Stopwatch.GetElapsedTime(preflightChangedAt).TotalMilliseconds<350)return;
            // Only the idle timer throttles DLL scans. REC and explicit checks always use full identity.
            if(warmingEncoder is{IsCompleted:false})return;
            if(!immediate && submittedPreflightKey!=null && Environment.TickCount64<nextLibraryPoll && key==lastPolledSettings)return;
            lastPolledSettings=key;nextLibraryPoll=Environment.TickCount64+2000;
            key=EncoderPreflight.Identity(snapshot);
            if(submittedPreflightKey==key)return;
            warmingEncoder=preflight.Get(snapshot);submittedPreflightKey=key;
        }
        // Invalid/incomplete edits and unavailable encoders are handled on REC, not by popups while editing.
        catch(Exception e) when(e is ArgumentException or InvalidOperationException or IOException or OverflowException or UnauthorizedAccessException)
        {pendingPreflightKey=null;}
    }
}
