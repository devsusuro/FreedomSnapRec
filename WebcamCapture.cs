using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
namespace FreedomSnapRec;
internal sealed record WebcamDevice(string Id,string Name)
{
    public override string ToString()=>Name;
}
internal sealed record WebcamFormat(string Kind,string Encoding,int Width,int Height,string Fps)
{
    internal string Id=>$"{Kind}|{Encoding}|{Width}|{Height}|{Fps}";
    public override string ToString()=>$"{Width} × {Height}, {Fps} fps, "+(Encoding=="mjpeg"?"MJPG":Encoding=="yuyv422"?"YUY2":Encoding);
}
internal sealed record WebcamOptions(string Device,string Format,string Mode,string Position,int Size,bool Show,string Key,bool SeparateFolder=false,string Folder="",int Blur=0,int Mosaic=0,float X=1,float Y=1,RectangleF? BlurRegion=null,RectangleF? MosaicRegion=null,int? HeightSize=null,bool KeepAspect=true,RectangleF? CropRegion=null)
{
    internal static WebcamOptions From(Settings s)=>new(s.WebcamDevice,s.WebcamFormat,s.WebcamSaveMode,s.WebcamPosition,s.WebcamSize,s.WebcamShowPreview,s.WebcamPreviewKey,s.WebcamSeparateFolder,s.WebcamOutputFolder,s.WebcamBlur,s.WebcamMosaic,s.WebcamX,s.WebcamY,s.WebcamBlurRegion==new RectangleF(0,0,1,1)?null:s.WebcamBlurRegion,s.WebcamMosaicRegion==new RectangleF(0,0,1,1)?null:s.WebcamMosaicRegion,s.WebcamHeightSize==s.WebcamSize?null:s.WebcamHeightSize,s.WebcamKeepAspect,s.WebcamCropRegion==new RectangleF(0,0,1,1)?null:s.WebcamCropRegion);
    internal void Apply(Settings s){s.WebcamDevice=Device;s.WebcamFormat=Format;s.WebcamSaveMode=Mode;s.WebcamPosition=Position;s.WebcamSize=Size;s.WebcamHeightSize=KeepAspect?Size:HeightSize??Size;s.WebcamKeepAspect=KeepAspect;s.WebcamCropRegion=CropRegion??new(0,0,1,1);s.WebcamShowPreview=Show;s.WebcamPreviewKey=Key;s.WebcamSeparateFolder=SeparateFolder;s.WebcamOutputFolder=Folder;s.WebcamBlur=Blur;s.WebcamMosaic=Mosaic;s.WebcamX=X;s.WebcamY=Y;s.WebcamBlurRegion=BlurRegion??new(0,0,1,1);s.WebcamMosaicRegion=MosaicRegion??new(0,0,1,1);}
}
internal static partial class WebcamCatalog
{
    internal static ProcessStartInfo StartInfo(string executable,IEnumerable<string> args)
    {
        var info=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true,StandardErrorEncoding=Encoding.UTF8};
        foreach(string arg in args)info.ArgumentList.Add(arg);return info;
    }
    static async Task<string> Listing(string executable,string[] args,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var process=new Process{StartInfo=StartInfo(executable,args)};process.Start();
        using var registration=timeout.Token.Register(()=>{try{if(!process.HasExited)process.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}});
        var error=process.StandardError.ReadToEndAsync();var output=process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);await output.ConfigureAwait(false);return await error.ConfigureAwait(false);
    }
    // Keep parsing independent from COM ownership and from UI synchronization contexts.
    internal static Task<WebcamDevice[]> ReadDevices(string executable,CancellationToken token)=>Cache.Devices(ToolKey(executable),()=>LoadDevices(executable),token);
    static async Task<WebcamDevice[]> LoadDevices(string executable){Interlocked.Increment(ref DeviceQueries);return ParseDevices(await Listing(executable,["-hide_banner","-list_devices","true","-f","dshow","-i","dummy"],CatalogLifetime.Token).ConfigureAwait(false));}
    internal static WebcamDevice[] ParseDevices(string text)
    {
        var list=new List<WebcamDevice>();bool video=false;
        foreach(string line in text.Split('\n'))
        {
            var item=Regex.Match(line,"\\\"(?<name>.*)\\\" \\((?<type>video|audio)\\)");
            if(item.Success){video=item.Groups["type"].Value=="video";if(video)list.Add(new(item.Groups["name"].Value,item.Groups["name"].Value));continue;}
            var alternative=Regex.Match(line,"Alternative name \\\"(?<id>.*)\\\"");if(video&&alternative.Success&&list.Count>0)list[^1]=list[^1] with{Id=alternative.Groups["id"].Value};
        }
        return list.ToArray();
    }
    internal static Task<WebcamFormat[]> Formats(string executable,WebcamDevice device,CancellationToken token)=>Cache.Formats(ToolKey(executable)+"|"+device.Id,()=>LoadFormats(executable,device),token);
    static async Task<WebcamFormat[]> LoadFormats(string executable,WebcamDevice device){Interlocked.Increment(ref FormatQueries);return ParseFormats(await Listing(executable,["-hide_banner","-list_options","true","-f","dshow","-i","video="+device.Id],CatalogLifetime.Token).ConfigureAwait(false));}
    internal static WebcamFormat[] ParseFormats(string text)
    {
        var list=new List<WebcamFormat>();
        foreach(Match m in Regex.Matches(text,@"(?<kind>vcodec|pixel_format)=(?<format>\w+)\s+min s=(?<w>\d+)x(?<h>\d+) fps=(?<fps>[\d.]+) max s=(?<mw>\d+)x(?<mh>\d+) fps=(?<mfps>[\d.]+)"))
        {
            foreach(var (w,h,fps) in new[]{("w","h","fps"),("mw","mh","mfps")})list.Add(new(m.Groups["kind"].Value,m.Groups["format"].Value,int.Parse(m.Groups[w].Value),int.Parse(m.Groups[h].Value),m.Groups[fps].Value));
        }
        return list.DistinctBy(f=>f.Id).ToArray();
    }
    internal static void AddInputOptions(List<string> args,WebcamFormat? format)
    {
        if(format is null)return;
        args.AddRange(["-video_size",$"{format.Width}x{format.Height}","-framerate",format.Fps,format.Kind=="vcodec"?"-vcodec":"-pixel_format",format.Encoding]);
    }
}
internal interface IWebcamPreview:IDisposable{Task Completion{get;}}
internal sealed class WebcamPreviewFrame(WebcamPreviewBuffers buffers,byte[] pixels):IDisposable
{
    WebcamPreviewBuffers? owner=buffers;
    internal byte[] Pixels{get;}=pixels;
    public void Dispose()=>Interlocked.Exchange(ref owner,null)?.Return(Pixels);
}
internal sealed class WebcamPreviewBuffers(int frameBytes)
{
    // At most one buffer each for the device read, UI queue and current frame.
    readonly SemaphoreSlim available=new(3,3);
    readonly Stack<byte[]> free=new(3);
    internal async ValueTask<WebcamPreviewFrame> Rent(CancellationToken token)
    {
        await available.WaitAsync(token).ConfigureAwait(false);
        lock(free)return new WebcamPreviewFrame(this,free.TryPop(out var pixels)?pixels:new byte[frameBytes]);
    }
    internal void Return(byte[] pixels)
    {
        lock(free)free.Push(pixels);
        available.Release();
    }
}
internal sealed class WebcamPreviewStream:IWebcamPreview
{
    internal const int Width=480,Height=270;
    internal int FrameWidth{get;}=480;
    internal int FrameHeight{get;}=270;
    readonly CancellationTokenSource stop=new();readonly Process process;bool disposed;
    public Task Completion{get;}
    internal static Size OutputSize(WebcamFormat? format,bool native)
    {
        if(native&&format is not null)return new(format.Width,format.Height);
        return new(Width,format is null?Height:Math.Max(2,((int)Math.Round((double)Width*format.Height/format.Width)+1)/2*2));
    }
    internal static string PreviewFilter(Size size,bool native)=>native?"fps=15":$"fps=15,scale={size.Width}:{size.Height}";
    internal WebcamPreviewStream(string executable,WebcamDevice device,WebcamFormat? format,Action<byte[]> frame,Action<string> failed,bool native=false)
        :this(executable,device,format,frame,null,failed,native){}
    internal static WebcamPreviewStream OpenReusable(string executable,WebcamDevice device,WebcamFormat? format,
        Action<WebcamPreviewFrame> frame,Action<string> failed,bool native)
        =>new(executable,device,format,null,frame,failed,native);
    WebcamPreviewStream(string executable,WebcamDevice device,WebcamFormat? format,Action<byte[]>? frame,
        Action<WebcamPreviewFrame>? ownedFrame,Action<string> failed,bool native)
    {
        native&=format is not null;
        var size=OutputSize(format,native);
        FrameWidth=size.Width;FrameHeight=size.Height;
        int frameBytes=checked(FrameWidth*FrameHeight*4);
        if(frameBytes<=0||frameBytes>256*1024*1024)throw new IOException(L.T("webcam.recordFormat"));
        var args=new List<string>{"-hide_banner","-loglevel","error","-f","dshow","-rtbufsize","32M"};WebcamCatalog.AddInputOptions(args,format);
        args.AddRange(["-i","video="+device.Id,"-an","-vf",PreviewFilter(size,native),"-pix_fmt","bgra","-f","rawvideo","pipe:1"]);
        process=new Process{StartInfo=WebcamCatalog.StartInfo(executable,args)};
        try{process.Start();}catch{process.Dispose();stop.Dispose();throw;}
        Completion=Task.Run(async()=>
        {
            var log=process.StandardError.ReadToEndAsync();
            try
            {
                var buffers=ownedFrame is not null?new WebcamPreviewBuffers(frameBytes):null;
                byte[]? readBuffer=buffers is null&&native?new byte[frameBytes]:null;
                while(!stop.IsCancellationRequested)
                {
                    if(buffers is null)
                    {
                        byte[] bytes=readBuffer??new byte[frameBytes];
                        await process.StandardOutput.BaseStream.ReadExactlyAsync(bytes,stop.Token).ConfigureAwait(false);
                        frame!(bytes);
                        continue;
                    }
                    var owned=await buffers.Rent(stop.Token).ConfigureAwait(false);
                    try
                    {
                        await process.StandardOutput.BaseStream.ReadExactlyAsync(owned.Pixels,stop.Token).ConfigureAwait(false);
                        ownedFrame!(owned);
                    }
                    catch{owned.Dispose();throw;}
                }
            }
            catch(OperationCanceledException){}
            catch(EndOfStreamException){if(!stop.IsCancellationRequested){await process.WaitForExitAsync().ConfigureAwait(false);failed(await log.ConfigureAwait(false));}}
            catch(Exception e){if(!stop.IsCancellationRequested)failed(e.Message);}
            finally{try{if(!process.HasExited)process.Kill();}catch{}await log.ConfigureAwait(false);process.Dispose();}
        });
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;stop.Cancel();try{if(!process.HasExited)process.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        _=Completion.ContinueWith(_=>stop.Dispose(),TaskScheduler.Default);
    }
}
