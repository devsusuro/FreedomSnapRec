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
        preflightTimer.Tick+=(s,e)=>{PollGpuChanges();PollEncoderPreflight();};
    }
    // Read only encoder-related UI values. Do not save INI, register keys, open audio,
    // or mutate capture settings merely to warm an encoder.
    internal Settings? PreflightSettings()
    {
        if(NoRecording)return null;
        if((HevcHdrActive(((EncoderChoice)((ComboBox)inputs["DirectEncoder"]).SelectedItem!).Id)||settings.Vp9Hdr&&S("Codec")=="VP9"||settings.Av1Hdr&&S("Codec")=="AV1"&&((EncoderChoice)((ComboBox)inputs["DirectEncoder"]).SelectedItem!).Id is "CPU" or "AMD" or "NVIDIA")||settings.CaptureTarget=="Webcam"||TargetBusy||editingEncoderSettings||changingLanguage||!direct.Checked||EffectiveMode=="소리만")return null;
        if(WaitingForDirectGpu)return null;
        var copy=settings.Snapshot();copy.EncodingMode="Direct";copy.Mode=EffectiveMode;
        copy.Container=S("Container");copy.Codec=S("Codec");ReadDirectEncoder(copy);
        if(HdrFfv1Options.Enabled(copy))return null;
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
            string key=EncoderPreflight.PollKey(snapshot);long now=Stopwatch.GetTimestamp();
            if(key!=pendingPreflightKey){pendingPreflightKey=key;preflightChangedAt=now;if(!immediate)return;}
            if(!immediate&&Stopwatch.GetElapsedTime(preflightChangedAt).TotalMilliseconds<350)return;
            // Only the idle timer throttles DLL scans. REC and explicit checks always use full identity.
            if(warmingEncoder is{IsCompleted:false})return;
            if(!immediate && Environment.TickCount64<nextLibraryPoll && key==lastPolledSettings)return;
            lastPolledSettings=key;nextLibraryPoll=Environment.TickCount64+2000;
            if(Ffv1VulkanOptions.Uses(snapshot))
            {
                var discovery=ffv1GpuDiscovery;
                if(!Ffv1VulkanDevices.IsCurrent(snapshot,discovery))
                {
                    StartFfv1GpuDiscovery();
                    return;
                }
                if(discovery?.IsCompletedSuccessfully!=true||discovery.Result.Length==0||FailedFfv1Device)return;
                if(snapshot.Ffv1VulkanDevice.Length>0&&!discovery.Result.Any(d=>d.Key==snapshot.Ffv1VulkanDevice))return;
                // The executable can change again after IsCurrent. Get builds the complete
                // identity (including the runtime device index), so do that off the UI thread.
                warmingEncoder=WarmVulkanAsync(preflight,snapshot);
                return;
            }
            key=EncoderPreflight.Identity(snapshot);
            if(submittedPreflightKey==key)return;
            warmingEncoder=preflight.Get(snapshot);submittedPreflightKey=key;
        }
        // Invalid/incomplete edits and unavailable encoders are handled on REC, not by popups while editing.
        catch(Exception e) when(PreflightUnavailable(e))
        {pendingPreflightKey=null;}
    }

    static bool PreflightUnavailable(Exception e)=>e is ArgumentException or InvalidOperationException or IOException
        or OverflowException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or TimeoutException or NotSupportedException;

    static async Task<EncoderPreflight.Prepared> WarmVulkanAsync(EncoderPreflight cache,Settings snapshot)
    {
        try{return await Task.Run(()=>cache.Get(snapshot)).ConfigureAwait(false);}
        catch(Exception e) when(PreflightUnavailable(e)){return new(e);}
    }
}
