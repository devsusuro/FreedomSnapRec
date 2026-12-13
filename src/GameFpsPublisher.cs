using System.IO.MemoryMappedFiles;
namespace FreedomSnapRec;

// Small, leased raster mailbox. The native renderer receives pixels, never
// executable code or pointers into the managed process.
internal sealed class GameFpsPublisher:IDisposable
{
    internal const int HeaderBytes=128,MaxBytes=16*1024*1024;
    internal const uint Magic=0x46505331;
    readonly MemoryMappedFile map;readonly MemoryMappedViewAccessor view;readonly Mutex mutex;
    TextOverlayRenderer? renderer;TextOverlayOptions? previous;long sequence;bool dirty,disposed;
    internal readonly IntPtr Window;internal readonly int ProcessId;
    internal static string Channel(IntPtr window,int pid)=>FormattableString.Invariant($@"Local\SnapRec.GameFps.{pid}.{window.ToInt64():X16}");
    internal GameFpsPublisher(IntPtr window,int pid)
    {
        Window=window;ProcessId=pid;string name=Channel(window,pid);
        map=MemoryMappedFile.CreateNew(name,HeaderBytes+MaxBytes);view=map.CreateViewAccessor();mutex=new Mutex(false,name+".lock");
        view.Write(0,Magic);view.Write(4,1);view.Write(8,HeaderBytes);view.Write(16,Environment.ProcessId);view.Write(40,window.ToInt64());
    }
    internal void Publish(TextOverlayOptions options)
    {
        if(previous!=options){renderer?.Dispose();renderer=new(options);previous=options;dirty=true;}
        var size=renderer!.Image.Size;byte[]? pixels=null;if(dirty||sequence==0)pixels=renderer.CopyRaster();
        bool held=false;
        try{
            try{held=mutex.WaitOne(5);}catch(AbandonedMutexException){held=true;}
            if(!held)return;
            if((long)size.Width*size.Height*4>MaxBytes)throw new IOException("FPS raster exceeds the native overlay limit.");
            if(pixels is not null){view.WriteArray(HeaderBytes,pixels,0,pixels.Length);view.Write(48,size.Width);view.Write(52,size.Height);view.Write(24,++sequence);dirty=false;}
            view.Write(64,100-options.Transparency);view.Write(68,options.X);view.Write(72,options.Y);view.Write(32,Environment.TickCount64);view.Write(12,1);
        }finally{if(held)mutex.ReleaseMutex();}
    }
    internal int Status=>view.ReadInt32(76);
    internal int Error=>view.ReadInt32(96);
    internal long Drawn=>view.ReadInt64(80);
    internal uint OutputEffect=>view.ReadUInt32(112);
    internal bool Fullscreen=>view.ReadInt32(116)!=0;
    internal bool Drawing=>Status==1&&view.ReadInt32(12)==1&&Environment.TickCount64-view.ReadInt64(32) is >=0 and <2000&&Environment.TickCount64-view.ReadInt64(88) is >=0 and <1000;
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        view.Write(12,0);view.Write(32,0);renderer?.Dispose();mutex.Dispose();view.Dispose();map.Dispose();
    }
}
