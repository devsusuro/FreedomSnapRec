using System.Threading.Channels;
namespace FreedomSnapRec;
internal readonly record struct EncoderQueuePlan(int Frames,long Bytes)
{
    internal const long MB=1024L*1024;
    internal const int MinimumMemoryMB=16,MaximumMemoryMB=4096;
    internal static readonly int[] ManualFrames={2,4,8,16,32,48,64};
    internal static bool SupportsFrameCount(int frames)=>frames==0||ManualFrames.Contains(frames);
    internal static EncoderQueuePlan Resolve(Settings settings,Size size)
    {
        if(size.Width<=0||size.Height<=0)throw new ArgumentOutOfRangeException(nameof(size));
        long frameBytes=checked((long)size.Width*size.Height*(HdrRecordingOptions.Enabled(settings)?8:4));
        int frames=settings.EncoderQueueFrames;
        if(frames==0)
        {
            long fits=(long)settings.EncoderQueueMemoryMB*MB/frameBytes;
            if(fits<1)throw new InvalidOperationException(L.T("queue.tooSmall",Math.Ceiling((double)frameBytes/MB)));
            frames=checked((int)fits);
        }
        else if(!ManualFrames.Contains(frames))throw new ArgumentOutOfRangeException(nameof(settings.EncoderQueueFrames));
        return new(frames,checked(frameBytes*frames));
    }
    internal Channel<(byte[] Pixels,TimeSpan Time)> CreateChannel()=>Channel.CreateBounded<(byte[],TimeSpan)>(new BoundedChannelOptions(Frames){SingleReader=true,SingleWriter=true,FullMode=BoundedChannelFullMode.Wait});
    internal Channel<T> CreateChannel<T>()=>Channel.CreateBounded<T>(new BoundedChannelOptions(Frames){SingleReader=true,SingleWriter=true,FullMode=BoundedChannelFullMode.Wait});
}
