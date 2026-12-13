using System.Diagnostics;

namespace FreedomSnapRec;

internal readonly record struct RecordingPauseBoundary(long Timestamp,TimeSpan Elapsed)
{
    internal static RecordingPauseBoundary Change(Stopwatch clock,bool paused)
    {
        if(paused)clock.Stop();
        var boundary=new RecordingPauseBoundary(Stopwatch.GetTimestamp(),clock.Elapsed);
        if(!paused)clock.Start();
        return boundary;
    }
}
