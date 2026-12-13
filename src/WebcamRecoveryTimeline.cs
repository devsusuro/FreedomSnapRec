using System.Buffers.Binary;

namespace FreedomSnapRec;

// A small append-only record lets recovery restore a suppressed camera frame
// even when the encoder had not flushed it before the recording process ended.
internal sealed class WebcamRecoveryTimeline : IDisposable
{
    internal const string Suffix=".source.webcam-timeline";
    static ReadOnlySpan<byte> Header=>"SNRCAM01"u8;
    readonly FileStream stream;
    long progress,committedLength;

    internal WebcamRecoveryTimeline(string path)
    {
        stream=new(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read,bufferSize:1);
        try{stream.Write(Header);stream.Flush();committedLength=Header.Length;}
        catch{stream.Dispose();throw;}
    }

    internal void Track(TimeSpan time,bool blank=false)
    {
        long ticks=Math.Max(0,time.Ticks);
        if(!blank&&ticks<=progress)return;
        Span<byte> entry=stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(entry,blank?~ticks:ticks);
        // An earlier failed write can leave only part of an entry behind.
        if(stream.Length!=committedLength)stream.SetLength(committedLength);
        if(stream.Position!=committedLength)stream.Position=committedLength;
        stream.Write(entry);
        stream.Flush();
        committedLength+=entry.Length;
        progress=Math.Max(progress,ticks);
    }

    internal static (double End,double? BlankAfter,bool Incomplete) Read(Stream stream,double lastVideoPts,CancellationToken ct)
    {
        Span<byte> entry=stackalloc byte[sizeof(long)];
        if(stream.Length<Header.Length)throw new InvalidDataException(L.T("recovery.webcamTimelineInvalid"));
        stream.ReadExactly(entry);
        if(!entry.SequenceEqual(Header))throw new InvalidDataException(L.T("recovery.webcamTimelineInvalid"));
        double end=0;
        double? blankAfter=null;
        while(stream.Length-stream.Position>=entry.Length)
        {
            ct.ThrowIfCancellationRequested();
            stream.ReadExactly(entry);
            long entryValue=BinaryPrimitives.ReadInt64LittleEndian(entry);
            bool blank=entryValue<0;
            double at=(blank?~entryValue:entryValue)/(double)TimeSpan.TicksPerSecond;
            end=Math.Max(end,at);
            // A boundary can round to the timestamp of the last saved frame.
            // Restore it conservatively when the temporary video ends there.
            if(blank&&at>=lastVideoPts-.002)blankAfter=Math.Min(blankAfter??at,at);
        }
        return(end,blankAfter,stream.Position!=stream.Length);
    }

    public void Dispose()=>stream.Dispose();
}
