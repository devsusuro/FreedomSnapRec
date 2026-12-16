namespace FreedomSnapRec;
public sealed partial class MainForm
{
    IntPtr lastExternalForeground;
    int lastExternalForegroundPid;
    internal Func<Point> RecordingPointerSource=()=>Cursor.Position;
    internal Func<IntPtr,CaptureWindow?> RecordingWindowSource=WindowCapture.Describe;
    void ObserveRecordingForeground()
    {
        var window=ForegroundWindowSource();
        int pid=WindowCapture.ProcessId(window);
        if(window!=IntPtr.Zero&&pid>0&&pid!=Environment.ProcessId){lastExternalForeground=window;lastExternalForegroundPid=pid;}
    }
    internal void SelectDynamicTarget(string policy)
    {
        if(TargetBusy)throw new InvalidOperationException(L.T("ui.078"));
        if(policy is not ("PointerDisplay" or "ActiveWindow" or "ActiveWindowClient"))throw new ArgumentException(nameof(policy));
        BeginTargetSelection();settings.GameWindowAutoDetect=false;
        settings.RecordingTargetPolicy=policy;settings.CaptureWindowHandle=0;settings.CaptureWindowProcessId=0;
        settings.CaptureTarget=policy=="PointerDisplay"?"Display":"Window";
        settings.CaptureWindowClientOnly=policy=="ActiveWindowClient";
        settings.CaptureDisplay=policy=="PointerDisplay"?Screen.FromPoint(RecordingPointerSource()).DeviceName:"";
        area.Hide();UpdateTargetControls();
    }
    internal void ResolveDynamicRecordingTarget()
    {
        string policy=settings.RecordingTargetPolicy;if(policy.Length==0||TargetBusy)return;
        if(policy=="PointerDisplay")
        {
            var screen=Screen.FromPoint(RecordingPointerSource());settings.CaptureTarget="Display";
            settings.CaptureDisplay=screen.DeviceName;settings.Area=screen.Bounds;
        }
        else
        {
            var window=ForegroundWindowSource();
            if(window==IntPtr.Zero||WindowCapture.ProcessId(window)==Environment.ProcessId)
            {
                window=lastExternalForeground;
                if(window==IntPtr.Zero||WindowCapture.ProcessId(window)!=lastExternalForegroundPid)throw new InvalidOperationException(L.T("target.windowUnavailable"));
            }
            var target=RecordingWindowSource(window)??throw new InvalidOperationException(L.T("target.windowUnavailable"));
            bool client=policy=="ActiveWindowClient";
            if(!WindowCapture.TryTargetBounds(target.Handle,client,out var bounds)||bounds.Width<16||bounds.Height<16||!WindowCapture.OwnedBy(target.Handle,target.ProcessId))
                throw new InvalidOperationException(L.T("target.windowUnavailable"));
            settings.CaptureTarget="Window";settings.CaptureWindowClientOnly=client;settings.CaptureDisplay="";
            settings.CaptureWindowHandle=target.Handle.ToInt64();settings.CaptureWindowProcessId=target.ProcessId;
            settings.CaptureWindowTitle=target.Title;settings.CaptureWindowProcess=target.Process;settings.Area=bounds;
        }
    }
    string TargetPolicyLabel=>settings.RecordingTargetPolicy switch
    {"PointerDisplay"=>"target.pointerDisplay","ActiveWindow"=>"target.activeWindow","ActiveWindowClient"=>"target.activeWindowClient",_=>""};
}
