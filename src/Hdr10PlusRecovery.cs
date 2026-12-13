using System.Buffers.Binary;
using System.Text;

namespace FreedomSnapRec;

internal static class Hdr10PlusRecovery
{
    internal const string Suffix=".source.hdr10plus";
    internal const string WorkPrefix=".snaprec-hdr10plus-";
    const string VideoExtension=".mkv";
    const int CompletionFields=sizeof(long)*2+1;
    static int VideoNameLength=>WorkPrefix.Length+32+VideoExtension.Length;
    static ReadOnlySpan<byte> CompleteMarker=>"\ncomplete\n"u8;

    internal static void Initialize(FileStream state,string videoPath)
    {
        state.Write(Encoding.ASCII.GetBytes(Path.GetFileName(videoPath)));
        state.Flush(flushToDisk:true);
    }

    internal readonly record struct Completion(string VideoPath,long Length,long Packets,bool NeedsMasteringDisplay)
    {
        internal FileStream? OpenVideo()
        {
            FileStream? video=null;
            try
            {
                video=new FileStream(VideoPath,FileMode.Open,FileAccess.Read,FileShare.Read);
                if(video.Length>0&&video.Length<=Length)return video;
            }
            catch(Exception error)when(error is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine(error);
            }
            video?.Dispose();
            return null;
        }
    }

    internal static void Complete(FileStream state,FileStream video,long packets,bool needsMasteringDisplay)
    {
        long length=video.Length;
        if(length==0||packets<=0)throw new IOException(L.T("recovery.empty"));
        video.Flush(flushToDisk:true);
        Span<byte> completion=stackalloc byte[CompletionFields+CompleteMarker.Length];
        BinaryPrimitives.WriteInt64LittleEndian(completion,length);
        BinaryPrimitives.WriteInt64LittleEndian(completion[sizeof(long)..],packets);
        completion[CompletionFields-1]=(byte)(needsMasteringDisplay?1:0);
        CompleteMarker.CopyTo(completion[CompletionFields..]);
        state.Write(completion);
        state.Flush(flushToDisk:true);
    }

    internal static Completion? ReadCompletion(string statePath,Stream state)
    {
        if(state.Length!=VideoNameLength+CompletionFields+CompleteMarker.Length)return null;
        Span<byte> contents=stackalloc byte[VideoNameLength+CompletionFields+CompleteMarker.Length];
        state.Position=0;
        state.ReadExactly(contents);
        if(!contents[(VideoNameLength+CompletionFields)..].SequenceEqual(CompleteMarker))return null;
        long length=BinaryPrimitives.ReadInt64LittleEndian(contents[VideoNameLength..]);
        long packets=BinaryPrimitives.ReadInt64LittleEndian(contents[(VideoNameLength+sizeof(long))..]);
        byte mastering=contents[VideoNameLength+CompletionFields-1];
        string name=Encoding.ASCII.GetString(contents[..VideoNameLength]);
        if(!name.StartsWith(WorkPrefix,StringComparison.Ordinal)||!name.EndsWith(VideoExtension,StringComparison.Ordinal)||
            !Guid.TryParseExact(name.AsSpan(WorkPrefix.Length,32),"N",out _))return null;
        if(length<=0||packets<=0||mastering>1)return null;
        return new(Path.Combine(Path.GetDirectoryName(statePath)!,name),length,packets,mastering==1);
    }
}
