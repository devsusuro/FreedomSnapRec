using System.Buffers.Binary;

namespace FreedomSnapRec;

// Each cluster contains one video block and its capture timestamp.
internal sealed class MatroskaFrameWriter(Stream output)
{
    long previous=-1,clusterTime;

    internal void Write(ReadOnlySpan<byte> packet,TimeSpan timestamp,bool key)
    {
        long ticks=Math.Max(previous+1,timestamp.Ticks/1000);
        previous=ticks;
        WriteBlock(packet,ticks,0,key);
    }

    internal void WritePresented(ReadOnlySpan<byte> packet,TimeSpan timestamp,bool key)
    {
        long ticks=timestamp.Ticks/1000;
        clusterTime=Math.Max(clusterTime,ticks);
        // VFR may have a gap longer than the signed block offset can describe.
        // Preserve the original PTS in a separate cluster and keep decode order.
        if(ticks-clusterTime<short.MinValue)clusterTime=ticks;
        WriteBlock(packet,clusterTime,checked((short)(ticks-clusterTime)),key);
    }

    void WriteBlock(ReadOnlySpan<byte> packet,long ticks,short relative,bool key)
    {
        ulong blockSize=(ulong)packet.Length+4;
        int timeSize=1;
        for(ulong remaining=(ulong)ticks>>8;remaining!=0;remaining>>=8)timeSize++;
        ulong clusterSize=(ulong)(2+timeSize+1+SizeLength(blockSize))+blockSize;

        Span<byte> header=stackalloc byte[35];
        BinaryPrimitives.WriteUInt32BigEndian(header,0x1F43B675);
        int offset=4+WriteSize(header[4..],clusterSize);
        header[offset++]=0xE7;
        header[offset++]=(byte)(0x80|timeSize);
        BinaryPrimitives.WriteUInt64BigEndian(header[offset..],(ulong)ticks<<(8*(8-timeSize)));
        offset+=timeSize;
        header[offset++]=0xA3;
        offset+=WriteSize(header[offset..],blockSize);
        header[offset]=0x81;
        BinaryPrimitives.WriteInt16BigEndian(header[(offset+1)..],relative);
        header[offset+3]=key?(byte)0x80:(byte)0;
        offset+=4;
        output.Write(header[..offset]);
        output.Write(packet);
    }

    internal static int SizeLength(ulong value)
    {
        int count=1;
        while(count<8&&value>=(1UL<<(7*count))-1)count++;
        return count;
    }

    internal static int WriteSize(Span<byte> bytes,ulong value)
    {
        int count=SizeLength(value);
        for(int i=count-1;i>=0;i--){bytes[i]=(byte)value;value>>=8;}
        bytes[0]|=(byte)(1<<(8-count));
        return count;
    }
}
