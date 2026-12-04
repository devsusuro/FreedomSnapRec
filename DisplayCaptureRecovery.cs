namespace FreedomSnapRec;

internal sealed class DisplayCaptureRecovery
{
    internal const int AccessLost=unchecked((int)0x887A0026);
    internal const int RetryIntervalMs=200;
    readonly Func<(string Name,Rectangle Bounds)[]> displays;
    readonly Func<long> tick,recordingTime;
    (string Name,Rectangle Bounds)[] targets=[];
    Rectangle area;
    long deadline,nextOpen,nextCheck;
    internal bool Pending=>deadline!=0;
    internal bool HasMoved{get;private set;}
    internal bool Expired=>Pending&&recordingTime()>=deadline;
    internal DisplayCaptureRecovery(Rectangle area,Func<long> recordingTime,Func<(string,Rectangle)[]>? displays=null,Func<long>? tick=null)
    {
        this.recordingTime=recordingTime;
        this.displays=displays??(()=>Screen.AllScreens.Select(s=>(s.DeviceName,s.Bounds)).ToArray());
        this.tick=tick??(()=>Environment.TickCount64);
        this.area=area;
        targets=TargetsAt(area);
    }
    (string Name,Rectangle Bounds)[] TargetsAt(Rectangle bounds)=>displays().Where(d=>d.Bounds.IntersectsWith(bounds)).ToArray();
    internal void Move(Rectangle next)
    {
        if(next==area)return;
        var nextTargets=TargetsAt(next);
        if(Pending&&(nextTargets.Length!=targets.Length||!targets.All(nextTargets.Contains)))
            deadline=recordingTime()+5000;
        HasMoved=true;area=next;targets=nextTargets;
        nextOpen=nextCheck=0;
    }
    bool SameTargets()
    {
        var current=TargetsAt(area);
        return targets.Length==current.Length&&targets.All(current.Contains);
    }
    internal bool TargetChanged()
    {
        long now=tick();
        if(now<nextCheck)return false;
        nextCheck=now+250;
        if(targets.Length==0)
        {
            targets=TargetsAt(area);
            return targets.Length>0;
        }
        return !SameTargets();
    }
    internal void Lost()
    {
        if(!Pending)deadline=recordingTime()+5000;
    }
    internal bool CanOpen()
    {
        long now=tick();
        if(now<nextOpen||Expired)return false;
        nextOpen=now+RetryIntervalMs;
        return (HasMoved||targets.Length>0)&&SameTargets();
    }
    internal void FrameReceived(){deadline=nextOpen=0;}
    internal static bool IsCaptureLost(int hr)=>hr is AccessLost or unchecked((int)0x887A0005) or unchecked((int)0x887A0007); // device removed or reset
    internal static bool IsCaptureLost(Exception error)=>IsCaptureLost(error.HResult)||error.InnerException is {} inner&&IsCaptureLost(inner);
    internal static bool IsOpenError(Exception error)=>error is IOException or InvalidOperationException||IsCaptureLost(error);
    internal static bool Applies(Settings s)=>s.CaptureTarget is "Rectangle" or "Display";
}
