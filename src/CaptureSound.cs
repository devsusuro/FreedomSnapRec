using System.Media;
namespace FreedomSnapRec;
internal static class ScreenshotSoundPaths
{
    internal static string Resolve(string text,string root)=>string.IsNullOrWhiteSpace(text)?"":Path.GetFullPath(text.Trim(),root);
    internal static string Store(string text,string root)
    {
        string full=Resolve(text,root);if(full.Length==0)return "";
        string relative=Path.GetRelativePath(root,full);
        return Path.IsPathRooted(relative)||relative==".."||relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)?full:".\\"+relative;
    }
}
// Preload file bytes and validate WAV once. Play uses the cached stream; no file I/O per capture.
internal sealed class CaptureSound : IDisposable
{
    sealed class Clip : IDisposable
    {
        readonly MemoryStream stream;internal readonly SoundPlayer Player;
        internal Clip(string path)
        {
            var bytes=File.ReadAllBytes(path);ValidatePcmWave(bytes);stream=new MemoryStream(bytes,false);Player=new SoundPlayer(stream);
            try{Player.Load();}catch{Player.Dispose();stream.Dispose();throw;}
        }
        public void Dispose(){Player.Dispose();stream.Dispose();}
    }
    static void ValidatePcmWave(byte[] bytes)
    {
        static uint U32(byte[] b,int at)=>System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at,4));
        static ushort U16(byte[] b,int at)=>System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at,2));
        static bool Tag(byte[] b,int at,string tag)=>b.AsSpan(at,4).SequenceEqual(System.Text.Encoding.ASCII.GetBytes(tag));
        void Invalid()=>throw new InvalidDataException(L.T("sound.invalidWav"));
        if(bytes.Length<12||!Tag(bytes,0,"RIFF")||!Tag(bytes,8,"WAVE")){Invalid();return;}
        long end=8L+U32(bytes,4);if(end>bytes.Length||end<12){Invalid();return;}
        bool format=false,data=false;int block=0;long dataBytes=0;
        for(long offset=12;offset+8<=end;)
        {
            int at=(int)offset;long size=U32(bytes,at+4),next=offset+8+size;if(next>end){Invalid();return;}
            int content=at+8;
            if(Tag(bytes,at,"fmt "))
            {
                if(size<16){Invalid();return;}
                int kind=U16(bytes,content),channels=U16(bytes,content+2),bits=U16(bytes,content+14);block=U16(bytes,content+12);
                bool pcm=kind==1;
                if(kind==65534&&size>=40)pcm=new Guid(bytes.AsSpan(content+24,16))==new Guid("00000001-0000-0010-8000-00aa00389b71");
                if(!pcm||channels<1||bits is not (8 or 16 or 24 or 32)||U32(bytes,content+4)==0||block!=channels*(bits/8)){Invalid();return;}
                format=true;
            }
            if(Tag(bytes,at,"data")){data=true;dataBytes+=size;}
            offset=next+(size&1);
        }
        if(!format||!data||dataBytes==0||block==0||dataBytes%block!=0)Invalid();
    }
    Task<Clip>? loading;string path="";int generation;bool disposed;
    internal Action<string>? PlayOverride;
    internal void Prepare(string resolvedPath)
    {
        // Retry the same path after a failed load: the file may have been restored.
        if(disposed||loading?.IsFaulted!=true&&string.Equals(path,resolvedPath,StringComparison.OrdinalIgnoreCase))return;
        generation++;path=resolvedPath;var old=loading;
        loading=path.Length==0?null:Task.Run(()=>new Clip(resolvedPath));
        if(old!=null)_=DisposeClipAsync(old);
    }
    static async Task DisposeClipAsync(Task<Clip> task){try{(await task.ConfigureAwait(false)).Dispose();}catch{/* Observe preload failures; report only on a requested playback. */}}
    internal async Task PlayAsync()
    {
        if(loading?.IsFaulted==true)Prepare(path); // The file may have been restored since it failed to load.
        var pending=loading;int version=generation;string file=path;if(pending==null||disposed)return;
        Clip clip=await pending;
        if(disposed||version!=generation)return;
        if(PlayOverride is {} play)play(file);else clip.Player.Play();
    }
    public void Dispose(){if(disposed)return;disposed=true;generation++;var old=loading;loading=null;if(old!=null)_=DisposeClipAsync(old);}
}
