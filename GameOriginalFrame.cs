using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal sealed class GameOriginalFrame:IDisposable
{
    const int MaxBytes=64*1024*1024,HeaderBytes=32;
    readonly MemoryMappedFile map;readonly MemoryMappedViewAccessor view;readonly Mutex mutex;
    GameOriginalFrame(MemoryMappedFile map,MemoryMappedViewAccessor view,Mutex mutex){this.map=map;this.view=view;this.mutex=mutex;}
    internal static GameOriginalFrame? Open(IntPtr window,int pid)
    {
        MemoryMappedFile? map=null;MemoryMappedViewAccessor? view=null;Mutex? mutex=null;
        try{string name=D3D12GameSource.Channel(window,pid)+".original";map=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.Read);view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read);mutex=Mutex.OpenExisting(name+".lock");return new(map,view,mutex);}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException or ArgumentException){mutex?.Dispose();view?.Dispose();map?.Dispose();return null;}
    }
    bool Header(long frame,long minimumCaptureTime,out Size size)
    {
        size=default;if(view.Capacity<HeaderBytes||view.ReadInt32(0)!=0x31435253||view.ReadInt32(12)!=0||view.ReadInt64(16)!=frame||(view.ReadInt64(24)&0x400000000L)==0)return false;
        int w=view.ReadInt32(4),h=view.ReadInt32(8);long bytes=(long)w*h*4;
        if(!ValidSize(new(w,h))||bytes+HeaderBytes>view.Capacity)return false;
        long end=bytes+HeaderBytes;
        if(minimumCaptureTime!=0&&((view.ReadInt64(24)&D3D12GameSource.CaptureTimeFlag)==0||
            end+sizeof(long)>view.Capacity||view.ReadInt64(end)<minimumCaptureTime))return false;
        size=new(w,h);return true;
    }
    internal static bool ValidSize(Size size)=>size.Width is >=16 and <=16384&&size.Height is >=16 and <=16384&&
        ((size.Width|size.Height)&1)==0&&(long)size.Width*size.Height*4<=MaxBytes;
    internal bool Match(long frame,out Size size,byte[]? pixels=null,Size expected=default,long minimumCaptureTime=0,bool wait=true)
    {
        size=default;long started=wait?Stopwatch.GetTimestamp():0;
        do{
            bool locked=false;
            try{
                try{locked=mutex.WaitOne(0);}catch(AbandonedMutexException){locked=true;return false;}
                if(locked&&Header(frame,minimumCaptureTime,out size)){
                    if(pixels is null)return true;
                    if(size!=expected||pixels.Length!=(long)size.Width*size.Height*4)return false;
                    GameFrameMemory.Copy(view,HeaderBytes,pixels);return true;
                }
            }finally{if(locked)mutex.ReleaseMutex();}
            if(!wait)return false;
            Thread.SpinWait(64);
        }while(Stopwatch.GetElapsedTime(started).TotalMilliseconds<2);
        return false;
    }
    public void Dispose(){mutex.Dispose();view.Dispose();map.Dispose();}
    internal static Rectangle FitBounds(Size from,Size to)
    {
        double scale=Math.Min((double)to.Width/from.Width,(double)to.Height/from.Height);
        int width=Math.Max(1,(int)Math.Round(from.Width*scale)),height=Math.Max(1,(int)Math.Round(from.Height*scale));
        return new((to.Width-width)/2,(to.Height-height)/2,width,height);
    }
    internal static void Fit(byte[] source,Size from,byte[] target,Size to,bool stretch=false)
    {
        if(source.Length!=(long)from.Width*from.Height*4||target.Length!=(long)to.Width*to.Height*4)throw new ArgumentException("Invalid BGRA dimensions");
        var a=GCHandle.Alloc(source,GCHandleType.Pinned);var b=GCHandle.Alloc(target,GCHandleType.Pinned);
        try{using var image=new Bitmap(from.Width,from.Height,from.Width*4,PixelFormat.Format32bppRgb,a.AddrOfPinnedObject());using var canvas=new Bitmap(to.Width,to.Height,to.Width*4,PixelFormat.Format32bppArgb,b.AddrOfPinnedObject());using var g=Graphics.FromImage(canvas);g.CompositingMode=CompositingMode.SourceCopy;g.InterpolationMode=InterpolationMode.HighQualityBilinear;g.PixelOffsetMode=PixelOffsetMode.Half;var bounds=stretch?new Rectangle(Point.Empty,to):FitBounds(from,to);if(bounds.Size!=to)g.Clear(Color.Black);using var attributes=new ImageAttributes();attributes.SetWrapMode(WrapMode.TileFlipXY);g.DrawImage(image,bounds,0,0,from.Width,from.Height,GraphicsUnit.Pixel,attributes);}
        finally{b.Free();a.Free();}
    }
}
