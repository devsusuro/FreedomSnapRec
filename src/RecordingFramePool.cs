namespace FreedomSnapRec;

// Exact-size, session-local buffers. Queue, previous-frame comparison and final
// CFR tail each hold a reference; an encoder can never see a recycled frame.
internal sealed class RecordingFramePool(int length,int retained)
{
    readonly object gate=new();readonly Stack<byte[]> free=new();bool closed;
    internal int CreatedBuffers{get;private set;}
    internal RecordingFrame Rent()=>new(this,RentPixels());
    internal byte[] RentPixels()
    {
        lock(gate){ObjectDisposedException.ThrowIf(closed,this);if(free.TryPop(out var ready))return ready;CreatedBuffers++;return new byte[length];}
    }
    internal void Return(byte[] bytes){lock(gate){if(!closed&&free.Count<retained)free.Push(bytes);}}
    internal void Clear(){lock(gate){closed=true;free.Clear();}}
}
internal sealed class RecordingFrame(RecordingFramePool pool,byte[] pixels):IDisposable
{
    int references=1;
    internal byte[] Pixels=>pixels;
    internal TimeSpan Time{get;set;}
    internal bool HasWebcamOverlay{get;set;}
    internal RecordingFrame Retain(){if(Interlocked.Increment(ref references)<=1)throw new ObjectDisposedException(nameof(RecordingFrame));return this;}
    public void Dispose(){int count=Interlocked.Decrement(ref references);if(count==0)pool.Return(pixels);else if(count<0)throw new InvalidOperationException("Recording frame released twice.");}
}
