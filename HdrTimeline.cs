namespace FreedomSnapRec;
// Raw HDR input has constant-rate timestamps. Fill gaps with the previous frame,
// rather than accelerating video when capture/conversion misses a deadline.
internal static class HdrTimeline
{
    internal static long Slot(TimeSpan time,int fps)
    {if(time<TimeSpan.Zero||fps is <1 or >240)throw new ArgumentOutOfRangeException();return checked(time.Ticks*fps/TimeSpan.TicksPerSecond);}
    internal static long End(TimeSpan time,int fps){_ = Slot(time,fps);return Math.Max(1,checked((time.Ticks*fps+TimeSpan.TicksPerSecond-1)/TimeSpan.TicksPerSecond));}
}
