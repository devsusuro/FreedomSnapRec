using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FreedomSnapRec;

internal static class CursorAnimation
{
    // USER32 returns a borrowed image handle and its display time in 1/60 s units.
    [DllImport("user32.dll")]static extern IntPtr GetCursorFrameInfo(IntPtr cursor,uint reserved,uint step,out uint rate,out uint steps);
    sealed record Timing(IntPtr Cursor,IntPtr First,uint FirstRate,long[] Ends);
    [ThreadStatic]static Timing? timing;
    static volatile bool unavailable;

    internal static IntPtr Image(IntPtr cursor,long timestamp)
    {
        if(cursor==IntPtr.Zero||unavailable)return cursor;
        try
        {
            var first=GetCursorFrameInfo(cursor,0,0,out uint firstRate,out uint count);
            if(first==IntPtr.Zero||count<2||count>4096||firstRate==0)return cursor;
            var table=timing;
            if(table is null||table.Cursor!=cursor||table.First!=first||table.FirstRate!=firstRate||table.Ends.Length!=count)
            {
                var ends=new long[count];ends[0]=firstRate;
                for(uint i=1;i<count;i++)
                {
                    if(GetCursorFrameInfo(cursor,0,i,out uint rate,out uint steps)==IntPtr.Zero||steps!=count)return first;
                    ends[i]=ends[i-1]+Math.Max(1u,rate);
                }
                timing=table=new(cursor,first,firstRate,ends);
            }
            long ticks=Math.Max(0,timestamp);
            long jiffy=(ticks/Stopwatch.Frequency*60+ticks%Stopwatch.Frequency*60/Stopwatch.Frequency)%table.Ends[^1];
            int pos=Array.BinarySearch(table.Ends,jiffy+1);
            uint step=(uint)(pos<0?~pos:pos);
            if(step==0)return first;
            var image=GetCursorFrameInfo(cursor,0,step,out _,out _);
            return image==IntPtr.Zero?first:image;
        }
        catch(EntryPointNotFoundException){unavailable=true;return cursor;}
    }
}
