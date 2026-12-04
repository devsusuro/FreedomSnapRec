namespace FreedomSnapRec;

internal sealed class FixedFrameTimeline(int fps,Action<byte[],TimeSpan> write)
{
    long next;

    // Hold the current slot until the next capture, so stop can still limit
    // the final slot to the actual recording duration.
    internal void WriteBefore(TimeSpan captureTime,byte[] pixels,bool roundToNearest=true)
    {
        var boundary=roundToNearest?captureTime+TimeSpan.FromTicks(TimeSpan.TicksPerSecond/(2L*fps)):captureTime;
        WriteUntil(HdrTimeline.Slot(boundary,fps),pixels);
    }

    internal void Finish(TimeSpan elapsed,byte[] pixels)
        =>WriteUntil(HdrTimeline.End(elapsed,fps),pixels);

    void WriteUntil(long end,byte[] pixels)
    {
        while(next<end)
        {
            write(pixels,TimeSpan.FromSeconds(next/(double)fps));
            next++;
        }
    }
}
