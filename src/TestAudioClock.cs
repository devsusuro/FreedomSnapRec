using System.Diagnostics;

namespace FreedomSnapRec;

// A delayed wake-up must deliver all due 10 ms packets before waiting again.
internal sealed class TestAudioClock
{
    readonly Stopwatch elapsed=Stopwatch.StartNew();
    long dueMs;
    public long MaxLagMs { get; private set; }

    public async Task WaitAsync()
    {
        dueMs+=10;
        long remaining;
        while((remaining=dueMs-elapsed.ElapsedMilliseconds)>0)
            await Task.Delay((int)remaining);
        MaxLagMs=Math.Max(MaxLagMs,elapsed.ElapsedMilliseconds-dueMs);
    }
}
