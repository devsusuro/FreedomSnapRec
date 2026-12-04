using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FreedomSnapRec;

internal sealed class SparseFileWriter(FileStream file)
{
    const uint SetSparse=0x000900C4;
    const uint SetZeroData=0x000980C8;
    const uint QueryAllocatedRanges=0x000940CF;
    const int MoreData=234, RangeSize=16;
    bool? supported;

    [StructLayout(LayoutKind.Sequential)]
    struct ZeroRange
    {
        internal long Start,End;
    }

    [DllImport("kernel32.dll",EntryPoint="DeviceIoControl")]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool MarkSparse(SafeFileHandle handle,uint code,IntPtr input,uint inputSize,
        IntPtr output,uint outputSize,out uint returned,IntPtr overlapped);

    [DllImport("kernel32.dll",EntryPoint="DeviceIoControl")]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool ZeroData(SafeFileHandle handle,uint code,ref ZeroRange input,uint inputSize,
        IntPtr output,uint outputSize,out uint returned,IntPtr overlapped);

    [StructLayout(LayoutKind.Sequential)]
    struct FileRange
    {
        internal long Offset,Length;
    }

    [DllImport("kernel32.dll",EntryPoint="DeviceIoControl",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool QueryRanges(SafeFileHandle handle,uint code,ref FileRange input,uint inputSize,
        [Out] FileRange[] ranges,uint outputSize,out uint returned,IntPtr overlapped);

    internal static List<(long Start,long End)>? AllocatedRanges(FileStream file,long start,long length,CancellationToken ct)
    {
        var ranges=new List<(long Start,long End)>();
        var buffer=new FileRange[128];
        var handle=file.SafeFileHandle;
        long end=checked(start+length);
        while(start<end)
        {
            ct.ThrowIfCancellationRequested();
            var query=new FileRange{Offset=start,Length=end-start};
            bool complete=QueryRanges(handle,QueryAllocatedRanges,ref query,RangeSize,buffer,
                (uint)(buffer.Length*RangeSize),out uint bytes,IntPtr.Zero);
            if(!complete&&Marshal.GetLastPInvokeError()!=MoreData)return null;
            if(bytes%RangeSize!=0||bytes>buffer.Length*RangeSize)return null;
            long next=start;
            for(int i=0;i<bytes/RangeSize;i++)
            {
                var range=buffer[i];
                if(range.Offset<0||range.Length<=0||range.Length>long.MaxValue-range.Offset)return null;
                long first=Math.Max(range.Offset,start),last=Math.Min(range.Offset+range.Length,end);
                if(first>=last||first<next)return null;
                ranges.Add((first,last));
                next=last;
            }
            if(complete)break;
            if(next<=start)return null;
            start=next;
        }
        return ranges;
    }

    internal bool TryAppendZeros(long byteCount)
    {
        if(supported==false)return false;
        var handle=file.SafeFileHandle;
        supported??=MarkSparse(handle,SetSparse,IntPtr.Zero,0,IntPtr.Zero,0,out _,IntPtr.Zero);
        if(supported!=true)return false;

        long start=file.Position;
        var range=new ZeroRange{Start=start,End=checked(start+byteCount)};
        // Publish the logical length immediately, including if recording is interrupted.
        file.SetLength(range.End);
        if(ZeroData(handle,SetZeroData,ref range,16,IntPtr.Zero,0,out _,IntPtr.Zero))
        {
            file.Position=range.End;
            return true;
        }

        supported=false;
        file.SetLength(start);
        file.Position=start;
        return false;
    }
}
