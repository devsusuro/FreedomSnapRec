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
    internal string? AutoGameLastError;
    Task<bool>? autoGameProbe;
    Task<bool>? autoGameMetadata;
    CaptureWindow? autoGameCandidate;
    bool autoGameStarting;
    internal Func<Settings,bool> AutoGameProbeSource = ProbeGameFrames;
    internal Func<IntPtr,CaptureWindow?>? AutoGameWindowSource=null;
    internal Func<CaptureWindow,bool> AutoGameCandidateSource = D3D12HookConnection.IsCandidate;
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
        BeginTargetSelection();settings.RecordingTargetPolicy="";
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
    int autoGameObservation;
    (IntPtr Handle,int Pid)? pendingGameWindow;
    // Keep an unsuccessful explicit request separate from the idle metadata cache.
    // A toolbar retry must not fall back to the last successful recording.
    (IntPtr Handle,int Pid)? requestedGameWindow;
    (IntPtr Handle,int Pid)? ToolbarGameWindow=>pendingGameWindow??requestedGameWindow??
        (autoGameCandidate is {} known?(known.Handle,known.ProcessId):null);
    void ForgetGameCandidate()
    {
        autoGameObservation++;
        pendingGameWindow=null;
        requestedGameWindow=null;
        autoGameCandidate=null;
    }
    readonly record struct AutoGameRequest(IntPtr Window,int Pid,int Revision);
    bool IsAutoGameMode=>settings.CaptureTarget=="GameWindow"&&settings.GameWindowAutoDetect;
    AutoGameRequest RequestedGame()
    {
        var window=ForegroundWindowSource();
        int pid=WindowCapture.ProcessId(window);
        if(window==IntPtr.Zero||pid==Environment.ProcessId)
            (window,pid)=ToolbarGameWindow??(new IntPtr(settings.CaptureWindowHandle),settings.CaptureWindowProcessId);
        return new(window,pid,recordingTargetRevision);
    }
    bool ConfirmedGame(IntPtr window)=>window!=IntPtr.Zero&&window.ToInt64()==settings.CaptureWindowHandle&&AutoGameHasTarget;
    bool MatchesGameSelection(AutoGameRequest game)=>IsAutoGameMode&&game.Revision==recordingTargetRevision&&
        game.Window.ToInt64()==settings.CaptureWindowHandle&&game.Pid==settings.CaptureWindowProcessId&&AutoGameHasTarget;
    static bool OtherForeground(IntPtr current,IntPtr requested)
        =>current!=requested&&current!=IntPtr.Zero&&WindowCapture.ProcessId(current)!=Environment.ProcessId;
    bool StillRequested(AutoGameRequest game,bool deferred)
    {
        if(!IsAutoGameMode||game.Revision!=recordingTargetRevision)return false;
        var current=ForegroundWindowSource();
        if(OtherForeground(current,game.Window))
        {
            if(deferred||ConfirmedGame(current))InvalidateTargetRequests();
            return false;
        }
        return game.Pid>0&&WindowCapture.OwnedBy(game.Window,game.Pid);
    }
    internal Task<bool> ObserveAutoGameWindow(bool force=false)
        =>ObserveGameForeground(force,null);

    Task<bool> ObserveGameForeground(bool force,AutoGameRequest? requested)
    {
        if(IsDisposed||Disposing||closingMain||!IsAutoGameMode||TargetBusy||preparingRecording)return Task.FromResult(false);
        // Remember focus changes observed between the request and its completion.
        // SnapRec itself and transient absence of a foreground window are allowed.
        if(!force&&recordingStartAfterScreenshot?.Game is {} queued)
        {
            if(queued.Revision==recordingTargetRevision&&OtherForeground(ForegroundWindowSource(),queued.Window))
                InvalidateTargetRequests();
            return Task.FromResult(false);
        }
        bool probing=autoGameProbe is {IsCompleted:false};
        if(!force&&probing&&requestedGameWindow is {} pending)
        {
            var current=ForegroundWindowSource();
            if(OtherForeground(current,pending.Handle))
            {
                if(ConfirmedGame(current))InvalidateTargetRequests();
                else autoGameObservation++; // Cancel this start, retain the explicit retry target.
            }
            return Task.FromResult(false);
        }
        if(capturingScreenshot||probing)return Task.FromResult(false);
        if(force)AutoGameLastError=null;
        var target=requested??(force?RequestedGame():null);
        var foreground=target?.Window??ForegroundWindowSource();
        int pid=target?.Pid??WindowCapture.ProcessId(foreground);
        if(!force&&(foreground==IntPtr.Zero||pid==Environment.ProcessId))return Task.FromResult(AutoGameHasTarget);
        if(pid<=0||!WindowCapture.OwnedBy(foreground,pid))return Task.FromResult(false);
        if(foreground.ToInt64()==settings.CaptureWindowHandle&&pid==settings.CaptureWindowProcessId)
        {
            ForgetGameCandidate();
            return Task.FromResult(true);
        }
        if(!force&&pendingGameWindow==(foreground,pid)&&autoGameMetadata is {IsCompleted:false})return autoGameMetadata;
        if(autoGameCandidate is {} known)
        {
            if(known.Handle!=foreground||known.ProcessId!=pid)autoGameCandidate=null;
            else if(!force)return Task.FromResult(AutoGameHasTarget);
        }
        int revision=recordingTargetRevision,observation=++autoGameObservation;
        pendingGameWindow=force?null:(foreground,pid);
        if(force)requestedGameWindow=(foreground,pid);
        var inspection=InspectGameWindow(new(foreground,pid,revision),observation,force?settings.Snapshot():null);
        if(force)autoGameProbe=inspection;
        else autoGameMetadata=inspection;
        return inspection;
    }

    async Task<bool> InspectGameWindow(AutoGameRequest game,int observation,Settings? draft)
    {
        var (foreground,pid,revision)=game;
        CaptureWindow? selected=null;
        try
        {
            selected=await Task.Run(()=>
            {
                // Idle candidates only need an identity. Read the current title on an explicit start.
                var candidate=AutoGameWindowSource is {} lookup?lookup(foreground):
                    WindowCapture.Describe(foreground,readTitle:draft is not null);
                if(candidate is null||candidate.Handle!=foreground||candidate.ProcessId!=pid||candidate.ProcessId==Environment.ProcessId||!AutomaticGameProcessAllowed(candidate.Process)||!AutoGameCandidateSource(candidate))return null;
                if(draft is null)return candidate;
                draft.CaptureWindowHandle=candidate.Handle.ToInt64();draft.CaptureWindowProcessId=candidate.ProcessId;
                draft.CaptureWindowTitle=candidate.Title;draft.CaptureWindowProcess=candidate.Process;draft.CaptureWindowClientOnly=true;
                draft.Area=WindowCapture.Prepare(draft);
                return AutoGameProbeSource(draft)?candidate:null;
            });
        }
        catch(Exception e)when(e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or TimeoutException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {if(draft is not null&&observation==autoGameObservation)AutoGameLastError=e.Message;Debug.WriteLine(e);}
        if(IsDisposed||Disposing||closingMain||revision!=recordingTargetRevision||!IsAutoGameMode||TargetBusy)return false;
        // A return to the confirmed game also clears a failed or superseded retry.
        if(draft is not null&&!StillRequested(game,deferred:false))return false;
        if(observation!=autoGameObservation)return false;
        pendingGameWindow=null;
        if(draft is null)
        {
            // The user can return to the toolbar while metadata is still being read.
            var current=ForegroundWindowSource();
            if(selected is not null&&(current==foreground||WindowCapture.ProcessId(current)==Environment.ProcessId)
                &&WindowCapture.OwnedBy(foreground,pid))
            {
                autoGameCandidate=selected;
                requestedGameWindow=null;
            }
            return AutoGameHasTarget;
        }
        if(selected is not null)
        {
            ForgetGameCandidate();
            settings.CaptureWindowHandle=selected.Handle.ToInt64();settings.CaptureWindowProcessId=selected.ProcessId;
            settings.CaptureWindowTitle=selected.Title;settings.CaptureWindowProcess=selected.Process;settings.Area=draft.Area;
            UpdateTargetControls();SetStatus(L.T("capture.game.autoFound",selected.Title),showDialog:false,passive:true);
            return AutoGameHasTarget;
        }
        return false;
    }
    bool AutoGameReadyForRecording(bool skipDelay,AutoGameRequest game)
    {
        if(autoGameStarting||autoGameProbe is {IsCompleted:false})return false;
        if(MatchesGameSelection(game))
        {
            ForgetGameCandidate();
            return true;
        }
        autoGameStarting=true;_ = StartWhenReady();return false;
        async Task StartWhenReady()
        {
            int revision=recordingTargetRevision;
            try
            {
                using var timing=GameConnectionTiming.Enter();
                bool ready=await ObserveGameForeground(true,game).WaitAsync(TimeSpan.FromMilliseconds(GameConnectionTiming.RequireRemaining()));
                if(IsDisposed||Disposing||revision!=recordingTargetRevision||settings.CaptureTarget!="GameWindow"||!settings.GameWindowAutoDetect||TargetBusy)return;
                if(!ready){if(AutoGameLastError is string error)SetStatus(error,L.T("ui.105"),forceDialog:true);else SetStatus(L.T("capture.game.autoWaiting"),showDialog:false,passive:true);return;}
                autoGameStarting=false;
                RecordingCommand(skipDelay,startOnly:true,game);
            }
            catch(TimeoutException){if(revision!=recordingTargetRevision)return;autoGameObservation++;if(!IsDisposed&&!Disposing)SetStatus(L.T("capture.game.connectTimeout"),L.T("ui.105"),forceDialog:true);}
            catch(Exception e){if(!IsDisposed&&!Disposing)SetStatus(e.Message,showDialog:false);}
            finally{autoGameStarting=false;}
        }
    }
}
