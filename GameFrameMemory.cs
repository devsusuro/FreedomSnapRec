using System.IO.MemoryMappedFiles;

namespace FreedomSnapRec;

internal static class GameFrameMemory
{
    // The caller holds the producer mutex for the lifetime of this copy.
    internal static unsafe void Copy(MemoryMappedViewAccessor view,long offset,Span<byte> destination)
    {
        if(offset<0||offset>view.Capacity-destination.Length)
            throw new InvalidDataException("Truncated game frame mapping.");
        var handle=view.SafeMemoryMappedViewHandle;
        byte* pointer=null;
        handle.AcquirePointer(ref pointer);
        try
        {
            new ReadOnlySpan<byte>(pointer+view.PointerOffset+offset,destination.Length).CopyTo(destination);
        }
        finally{handle.ReleasePointer();}
    }
}
