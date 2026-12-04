using System.Diagnostics;

namespace FreedomSnapRec;
public sealed partial class MainForm
{
    static readonly HashSet<string> AutomaticGameExcludedProcesses=new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer","ChatGPT","Codex","notepad","notepad++","notepad2","notepad3","NexusFile","steam","steamwebhelper",
        "chrome","msedge","firefox","msedgewebview2","pwsh","powershell","cmd","conhost",
        "SearchApp","SearchHost","StartMenuExperienceHost","ShellExperienceHost","TextInputHost"
    };
    internal static bool AutomaticGameProcessAllowed(string name)=>!AutomaticGameExcludedProcesses.Contains(name);
    int autoGameRevision;
    internal string? AutoGameLastError;
    Task<bool>? autoGameProbe;
    Task<bool>? autoGameMetadata;
    CaptureWindow? autoGameCandidate;
    bool autoGameStarting,autoGameStartValidated;
    internal Func<Settings,bool> AutoGameProbeSource = ProbeGameFrames;
    internal Func<IntPtr,CaptureWindow?> AutoGameWindowSource = WindowCapture.Describe;
    static bool ProbeGameFrames(Settings draft)
    {
        using var timing=GameConnectionTiming.Enter();
        // Only the foreground candidate is hooked, never the entire window list.
        using var connection=D3D12HookConnection.Open(draft);
        var window=new IntPtr(draft.CaptureWindowHandle);
        bool hdr=HdrRecordingOptions.Enabled(draft);
        draft.Area=hdr?GameHdrGameSource.Prepare(draft):D3D12GameSource.Prepare(draft);
        using DirectRecordingSession.IFrameSource source=hdr?new GameHdrGameSource(draft):new D3D12GameSource(draft,draft.Area.Size);
        var pixels=new byte[checked(draft.Area.Width*draft.Area.Height*(hdr?8:4))];
        var timer=Stopwatch.StartNew();
        do{if(source.Read(pixels)>0)return true;Thread.Sleep(10);}while(timer.ElapsedMilliseconds<1000&&GameConnectionTiming.Remaining>0);
        return false;
    }
    internal void SelectAutomaticGame()
    {
        if(TargetBusy||preparingRecording)throw new InvalidOperationException(L.T("ui.078"));
        settings.RecordingTargetPolicy="";RememberRectangle();autoGameRevision++;autoGameCandidate=null;
        settings.CaptureTarget="GameWindow";settings.GameWindowAutoDetect=true;
        settings.CaptureWindowHandle=0;settings.CaptureWindowProcessId=0;
        settings.CaptureWindowTitle="";settings.CaptureWindowProcess="";
        settings.CaptureWindowClientOnly=true;settings.CaptureDisplay="";
        windowHighlight.Clear();ApplyDisplayChoice();
        foreach(ToolStripMenuItem item in targetMenu.Items.OfType<ToolStripMenuItem>())
        {
            item.Checked=item.Tag?.ToString()=="GameWindow";
            if(item.Checked)foreach(ToolStripMenuItem child in item.DropDownItems.OfType<ToolStripMenuItem>())child.Checked=child.Tag is not CaptureWindow&&child.Enabled;
        }
    }
    bool AutoGameHasTarget=>settings.CaptureWindowHandle!=0&&WindowCapture.OwnedBy(new IntPtr(settings.CaptureWindowHandle),settings.CaptureWindowProcessId);
    internal Task<bool> ObserveAutoGameWindow(bool force=false)
    {
        // A DX module is not evidence of a game (editors and file managers use
        // GPU rendering too). Idle focus changes must never inject a DLL.
        // Remember window/module metadata while idle. Verify its frames only
        // for an explicit recording request, including toolbar requests made
        // after the user returns from that window to SnapRec.
        if(IsDisposed||Disposing||capturingScreenshot||settings.CaptureTarget!="GameWindow"||!settings.GameWindowAutoDetect||TargetBusy||preparingRecording)return Task.FromResult(false);
        if(force&&autoGameProbe is {IsCompleted:false})return autoGameProbe;
        if(!force&&autoGameMetadata is {IsCompleted:false})return autoGameMetadata;
        var foreground=ForegroundWindowSource();
        // Returning to SnapRec, its menus or its dialogs retains the last verified target.
        if(foreground==IntPtr.Zero||WindowCapture.ProcessId(foreground)==Environment.ProcessId)
        {
            if(force&&autoGameCandidate is {} candidate&&WindowCapture.OwnedBy(candidate.Handle,candidate.ProcessId))foreground=candidate.Handle;
            else return Task.FromResult(AutoGameHasTarget);
        }
        if(AutoGameHasTarget&&foreground.ToInt64()==settings.CaptureWindowHandle)return Task.FromResult(true);
        int revision=autoGameRevision;
        var draft=settings.Snapshot();
        return force?autoGameProbe=Inspect():autoGameMetadata=Inspect();
        async Task<bool> Inspect()
        {
            CaptureWindow? selected=null;if(force)AutoGameLastError=null;
            try
            {
                selected=await Task.Run(()=>
                {
                    var candidate=AutoGameWindowSource(foreground);
                    if(candidate is null||candidate.ProcessId==Environment.ProcessId||!AutomaticGameProcessAllowed(candidate.Process)||!D3D12HookConnection.IsCandidate(candidate))return null;
                    if(!force)return candidate;
                    draft.CaptureWindowHandle=candidate.Handle.ToInt64();draft.CaptureWindowProcessId=candidate.ProcessId;
                    draft.CaptureWindowTitle=candidate.Title;draft.CaptureWindowProcess=candidate.Process;draft.CaptureWindowClientOnly=true;
                    draft.Area=WindowCapture.Prepare(draft);
                    return AutoGameProbeSource(draft)?candidate:null;
                });
            }
            catch(Exception e)when(e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or TimeoutException or UnauthorizedAccessException)
            {if(force)AutoGameLastError=e.Message;Debug.WriteLine(e);}
            if(IsDisposed||Disposing||revision!=autoGameRevision||settings.CaptureTarget!="GameWindow"||!settings.GameWindowAutoDetect||TargetBusy)return false;
            if(!force)
            {
                if(selected is not null&&ForegroundWindowSource()==foreground)autoGameCandidate=selected;
                return AutoGameHasTarget;
            }
            if(selected is not null&&WindowCapture.OwnedBy(selected.Handle,selected.ProcessId))
            {
                // A target change during the asynchronous probe must not select an old foreground window.
                var current=ForegroundWindowSource();
                if(current!=foreground&&current!=IntPtr.Zero&&WindowCapture.ProcessId(current)!=Environment.ProcessId)return false;
                settings.CaptureWindowHandle=selected.Handle.ToInt64();settings.CaptureWindowProcessId=selected.ProcessId;
                settings.CaptureWindowTitle=selected.Title;settings.CaptureWindowProcess=selected.Process;settings.Area=draft.Area;
                UpdateTargetControls();SetStatus(L.T("capture.game.autoFound",selected.Title),showDialog:false,passive:true);
            }
            return AutoGameHasTarget;
        }
    }
    bool AutoGameReadyForRecording(bool skipDelay)
    {
        if(autoGameStartValidated)return AutoGameHasTarget;
        if(autoGameStarting)return false;
        var foreground=ForegroundWindowSource();
        if(autoGameProbe is not {IsCompleted:false}&&AutoGameHasTarget&&(foreground.ToInt64()==settings.CaptureWindowHandle||(WindowCapture.ProcessId(foreground)==Environment.ProcessId&&(autoGameCandidate is null||autoGameCandidate.Handle.ToInt64()==settings.CaptureWindowHandle))))return true;
        autoGameStarting=true;_ = StartWhenReady();return false;
        async Task StartWhenReady()
        {
            int revision=autoGameRevision;
            try
            {
                using var timing=GameConnectionTiming.Enter();
                bool ready=await ObserveAutoGameWindow(force:true).WaitAsync(TimeSpan.FromMilliseconds(GameConnectionTiming.RequireRemaining()));
                if(IsDisposed||Disposing||revision!=autoGameRevision||settings.CaptureTarget!="GameWindow"||!settings.GameWindowAutoDetect||TargetBusy)return;
                if(!ready){if(AutoGameLastError is string error)SetStatus(error,L.T("ui.105"),forceDialog:true);else SetStatus(L.T("capture.game.autoWaiting"),showDialog:false,passive:true);return;}
                autoGameStartValidated=true;ToggleRecordingCore(skipDelay);
            }
            catch(TimeoutException){if(!IsDisposed&&!Disposing)SetStatus(L.T("capture.game.connectTimeout"),L.T("ui.105"),forceDialog:true);}
            catch(Exception e){if(!IsDisposed&&!Disposing)SetStatus(e.Message,showDialog:false);}
            finally{autoGameStarting=false;autoGameStartValidated=false;}
        }
    }
}
