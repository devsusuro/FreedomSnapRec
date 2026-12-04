using NAudio.Wave;

namespace FreedomSnapRec;

// Keep regular WAV compatibility for short recordings. The reserved JUNK
// chunk becomes RF64's ds64 chunk without moving any PCM data.
internal sealed class RecordingWaveWriter : IDisposable
{
    const int SizeChunkOffset=12;
    const uint SizeChunkBytes=28;
    readonly BinaryWriter writer;
    readonly Stream output;
    readonly int blockAlign;
    readonly long factPosition;
    readonly long dataStart;
    readonly SparseFileWriter? sparse;
    long dataLength;
    bool rf64,disposed;

    internal RecordingWaveWriter(string path,WaveFormat format,long offsetFrames=0):
        this(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read),format,offsetFrames){}

    internal RecordingWaveWriter(Stream output,WaveFormat format,long offsetFrames=0)
    {
        this.output=output;
        writer=new BinaryWriter(output);
        try
        {
            blockAlign=format.BlockAlign;
            if(output is FileStream file&&OperatingSystem.IsWindows()&&format.BitsPerSample>8&&
                format.Encoding is WaveFormatEncoding.Pcm or WaveFormatEncoding.IeeeFloat or WaveFormatEncoding.Extensible)
                sparse=new(file);
            writer.Write("RIFF"u8);writer.Write(0u);writer.Write("WAVE"u8);
            writer.Write("JUNK"u8);writer.Write(SizeChunkBytes);
            WriteLargeSizes(0,0);
            writer.Write("fmt "u8);format.Serialize(writer);
            if((output.Position&1)!=0)writer.Write((byte)0);
            if(format.Encoding!=WaveFormatEncoding.Pcm&&format.BitsPerSample!=0)
            {
                writer.Write("fact"u8);writer.Write(4u);
                factPosition=output.Position;
                writer.Write(0u);
            }
            if(offsetFrames>0)
            {
                writer.Write("srOf"u8);writer.Write(8u);writer.Write(offsetFrames);
            }
            writer.Write("data"u8);writer.Write(0u);
            dataStart=output.Position;
        }
        catch{writer.Dispose();throw;}
    }

    internal void Write(byte[] buffer,int offset,int count)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        ReadOnlySpan<byte> pcm=buffer.AsSpan(offset,count);
        long next=checked(dataLength+pcm.Length);
        if(!rf64&&RiffSize(next)>uint.MaxValue)PromoteToRf64();
        writer.Write(pcm);
        dataLength=next;
    }

    internal void WriteSilence(byte[] silence,long count)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if(count==0)return;
        if(sparse is not null)
        {
            long next=checked(dataLength+count);
            if(!rf64&&RiffSize(next)>uint.MaxValue)PromoteToRf64();
            if(sparse.TryAppendZeros(count))
            {
                dataLength=next;
                return;
            }
        }
        while(count>0)
        {
            int bytes=(int)Math.Min(count,silence.Length);
            Write(silence,0,bytes);
            count-=bytes;
        }
    }

    long RiffSize(long length)=>checked(dataStart+length+(length&1)-8);

    void WriteLargeSizes(long riffSize,long length)
    {
        writer.Write((ulong)riffSize);
        writer.Write((ulong)length);
        writer.Write((ulong)(length/blockAlign));
        writer.Write(0u);
    }

    void PromoteToRf64()
    {
        long position=output.Position;
        output.Position=SizeChunkOffset;
        writer.Write("ds64"u8);
        output.Position=dataStart-4;
        writer.Write(uint.MaxValue);
        output.Position=0;
        writer.Write("RF64"u8);writer.Write(uint.MaxValue);
        // Leave ds64 sizes zero until close. Recovery can then use the
        // physical PCM length if recording is interrupted.
        output.Position=position;
        rf64=true;
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        try
        {
            long actual=output.Length-dataStart;
            // Keep complete samples if a failed write appended part of a frame.
            long length=actual-actual%blockAlign;
            if(actual!=length)output.SetLength(dataStart+length);
            long riffSize=RiffSize(length);
            if(!rf64&&riffSize>uint.MaxValue)PromoteToRf64();
            if(rf64)
            {
                output.Position=SizeChunkOffset+8;
                WriteLargeSizes(riffSize,length);
            }
            else
            {
                output.Position=4;writer.Write((uint)riffSize);
                output.Position=dataStart-4;writer.Write((uint)length);
            }
            if(factPosition!=0)
            {
                output.Position=factPosition;
                writer.Write((uint)Math.Min(length/blockAlign,uint.MaxValue));
            }
            if((length&1)!=0)
            {
                output.Position=dataStart+length;
                writer.Write((byte)0);
            }
        }
        finally{writer.Dispose();}
    }
}
