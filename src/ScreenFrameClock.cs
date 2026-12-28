using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FreedomSnapRec;

// The screen reader and the fixed-rate writer share integer frame boundaries.
// Keep waits local to the capture thread. Do not change the system timer period.
internal sealed class ScreenFrameClock : WaitHandle
{
    const uint HighResolution=2,TimerAccess=0x00100002; // SYNCHRONIZE | TIMER_MODIFY_STATE
    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern SafeWaitHandle CreateWaitableTimerExW(IntPtr attributes,IntPtr name,uint flags,uint access);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern bool SetWaitableTimer(SafeWaitHandle handle,ref long due,int period,IntPtr callback,IntPtr state,bool resume);

    readonly int fps;
    readonly long period;
    internal TimeSpan Due {get;private set;}

    internal ScreenFrameClock(int fps)
    {
        this.fps=fps;
        period=(TimeSpan.TicksPerSecond+fps-1)/fps;
        SafeWaitHandle=CreateWaitableTimerExW(IntPtr.Zero,IntPtr.Zero,HighResolution,TimerAccess);
    }

    internal bool WaitIfEarly(TimeSpan now,bool poll=false)
    {
        long ticks=(Due-now).Ticks;
        if(ticks<=0)return false;
        // Return regularly to service stop, pause and cursor requests even at 1 fps.
        long delay=-Math.Min(ticks,TimeSpan.TicksPerMillisecond*(poll?4:16));
        if(!SafeWaitHandle.IsInvalid && SetWaitableTimer(SafeWaitHandle,ref delay,0,IntPtr.Zero,IntPtr.Zero,false))
            WaitOne(20);
        else Thread.Sleep(1);
        return !poll;
    }

    // Thread.Sleep(1) can last a whole 15.6 ms system tick and miss a 60 fps frame.
    internal void Wait(double seconds)
    {
        long delay=-(long)(seconds*TimeSpan.TicksPerSecond);
        if(!SafeWaitHandle.IsInvalid && SetWaitableTimer(SafeWaitHandle,ref delay,0,IntPtr.Zero,IntPtr.Zero,false))
            WaitOne(20);
        else Thread.Sleep(1);
    }

    internal TimeSpan Assign(TimeSpan requested,TimeSpan received)
    {
        // A blocking read can miss entire frames. Do not backdate it across a stall.
        long slot=HdrTimeline.Slot(received-requested>=TimeSpan.FromTicks(period)?received:requested,fps);
        TimeSpan Boundary(long index)=>TimeSpan.FromTicks((index*TimeSpan.TicksPerSecond+fps-1)/fps);
        Due=Boundary(slot+1);
        return Boundary(slot);
    }
}
