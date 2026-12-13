using System.Collections;
using System.Threading.Channels;

namespace FreedomSnapRec;

internal sealed class Hdr10PlusFrameMetadata:IDisposable
{
    readonly FileStream? file;readonly BitArray? consumed;readonly ChannelReader<byte[]>? live;
    readonly Dictionary<long,byte[]> pending=new();long next,used;
    internal long Used=>used;
    internal Hdr10PlusFrameMetadata(string path)
    {
        file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
        if(file.Length==0||file.Length%50!=0||file.Length/50>int.MaxValue){file.Dispose();throw new InvalidDataException("Invalid HDR10+ metadata file.");}
        consumed=new(checked((int)(file.Length/50)));
    }
    internal Hdr10PlusFrameMetadata(ChannelReader<byte[]> reader)=>live=reader;
    internal byte[] Get(long index)
    {
        byte[] payload;
        if(file is not null)
        {
            if(index<0||index>=consumed!.Length||consumed[(int)index])throw new InvalidDataException("Invalid or duplicate HDR10+ frame timestamp.");
            file.Position=index*50;if(file.ReadByte()!=49)throw new InvalidDataException("Invalid HDR10+ metadata length.");
            payload=new byte[49];file.ReadExactly(payload);consumed[(int)index]=true;
        }
        else
        {
            if(index<0||index-next>4096)throw new InvalidDataException("Excessive HDR10+ frame reordering.");
            while(next<=index)
            {
                if(!live!.WaitToReadAsync().AsTask().GetAwaiter().GetResult()||!live.TryRead(out var data))
                    throw new InvalidDataException("Missing HDR10+ frame metadata.");
                if(data.Length!=49)throw new InvalidDataException("Invalid HDR10+ metadata length.");
                if(pending.Count>=4096)throw new InvalidDataException("Excessive pending HDR10+ metadata.");
                pending.Add(next++,data);
            }
            if(!pending.Remove(index,out payload!))throw new InvalidDataException("Duplicate HDR10+ frame timestamp.");
        }
        used++;return payload;
    }
    internal void Complete()
    {
        if(file is not null)
        {
            if(used!=consumed!.Length)throw new InvalidDataException("HDR10+ metadata frame count mismatch.");
        }
        else if(pending.Count!=0||live!.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
            throw new InvalidDataException("HDR10+ metadata frame count mismatch.");
    }
    public void Dispose()=>file?.Dispose();
}
