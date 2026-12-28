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
    internal double Rate=>ParseRate(Fps);
    internal (string Min,string Max)? RateRange{get;init;}
    internal bool AdvertisedFixedRate{get;init;}
    internal string? FallbackRate{get;init;}
    internal static double ParseRate(string value)=>double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out double rate)&&double.IsFinite(rate)&&rate>0?rate:0;
    public override string ToString()=>$"{Width} × {Height}, {Fps} fps, "+(Encoding=="mjpeg"?"MJPG":Encoding=="yuyv422"?"YUY2":Encoding);
}
internal sealed record WebcamOptions(string Device,string Format,string Mode,string Position,int Size,bool Show,string Key,bool SeparateFolder=false,string Folder="",int Blur=0,int Mosaic=0,float X=1,float Y=1,RectangleF? BlurRegion=null,RectangleF? MosaicRegion=null,int? HeightSize=null,bool KeepAspect=true,RectangleF? CropRegion=null)
{
    internal static WebcamOptions From(Settings s)=>new(s.WebcamDevice,s.WebcamFormat,s.WebcamSaveMode,s.WebcamPosition,s.WebcamSize,s.WebcamShowPreview,s.WebcamPreviewKey,s.WebcamSeparateFolder,s.WebcamOutputFolder,s.WebcamBlur,s.WebcamMosaic,s.WebcamX,s.WebcamY,s.WebcamBlurRegion==new RectangleF(0,0,1,1)?null:s.WebcamBlurRegion,s.WebcamMosaicRegion==new RectangleF(0,0,1,1)?null:s.WebcamMosaicRegion,s.WebcamHeightSize==s.WebcamSize?null:s.WebcamHeightSize,s.WebcamKeepAspect,s.WebcamCropRegion==new RectangleF(0,0,1,1)?null:s.WebcamCropRegion);
    internal void Apply(Settings s){s.WebcamDevice=Device;s.WebcamFormat=Format;s.WebcamSaveMode=Mode;s.WebcamPosition=Position;s.WebcamSize=Size;s.WebcamHeightSize=KeepAspect?Size:HeightSize??Size;s.WebcamKeepAspect=KeepAspect;s.WebcamCropRegion=CropRegion??new(0,0,1,1);s.WebcamShowPreview=Show;s.WebcamPreviewKey=Key;s.WebcamSeparateFolder=SeparateFolder;s.WebcamOutputFolder=Folder;s.WebcamBlur=Blur;s.WebcamMosaic=Mosaic;s.WebcamX=X;s.WebcamY=Y;s.WebcamBlurRegion=BlurRegion??new(0,0,1,1);s.WebcamMosaicRegion=MosaicRegion??new(0,0,1,1);}
}
internal static partial class WebcamCatalog
{
    readonly record struct InputRetryKey(string Tool,string Device,string Preferred,int? TargetFps,bool Preview);
    static readonly object inputRetryGate=new();
    static readonly Dictionary<InputRetryKey,(string Format,long At)> timedOutInputs=new();

    static void RememberInputTimeout(InputRetryKey key,string format)
    {
        lock(inputRetryGate)
        {
            if(timedOutInputs.Count>=32&&!timedOutInputs.ContainsKey(key))
                timedOutInputs.Remove(timedOutInputs.MinBy(entry=>entry.Value.At).Key);
            timedOutInputs[key]=(format,Environment.TickCount64);
        }
    }

    static WebcamFormat?[] RetryOrder(InputRetryKey key,WebcamFormat?[] candidates)
    {
        string failed;
        lock(inputRetryGate)
        {
            if(!timedOutInputs.TryGetValue(key,out var previous))return candidates;
            if(Environment.TickCount64-previous.At>120_000)
            {
                timedOutInputs.Remove(key);
                return candidates;
            }
            failed=previous.Format;
        }
        int next=Array.FindIndex(candidates,candidate=>candidate?.Id==failed)+1;
        return next==0||next==candidates.Length?candidates:[..candidates.Skip(next),..candidates.Take(next)];
    }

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
    const string AudioInputCategory="{33D9A762-90C8-11D0-BD43-00A0C911CE86}";
    internal static WebcamDevice[] ParseDevices(string text)
    {
        var list=new List<WebcamDevice>();bool video=false;
        foreach(string line in text.Split('\n'))
        {
            // FFmpeg also prints "(none)" and combined types such as "(audio, video)".
            var item=Regex.Match(line,"\\\"(?<name>.*)\\\" \\((?<types>[^)]*)\\)");
            if(item.Success){video=item.Groups["types"].Value.Split(", ").Contains("video");if(video)list.Add(new(item.Groups["name"].Value,item.Groups["name"].Value));continue;}
            var alternative=Regex.Match(line,"Alternative name \\\"(?<id>.*)\\\"");
            if(!video||!alternative.Success||list.Count==0)continue;
            string id=alternative.Groups["id"].Value;
            // A device can also be listed as an audio input, which cannot be opened as video.
            if(id.Contains(AudioInputCategory,StringComparison.OrdinalIgnoreCase)){list.RemoveAt(list.Count-1);video=false;}
            else list[^1]=list[^1] with{Id=id};
        }
        return list.ToArray();
    }
    internal static Task<WebcamFormat[]> Formats(string executable,WebcamDevice device,CancellationToken token)=>Cache.Formats(ToolKey(executable)+"|"+device.Id,()=>LoadFormats(executable,device),token);
    static async Task<WebcamFormat[]> LoadFormats(string executable,WebcamDevice device){Interlocked.Increment(ref FormatQueries);return ParseFormats(await Listing(executable,["-hide_banner","-list_options","true","-f","dshow","-i","video="+device.Id],CatalogLifetime.Token).ConfigureAwait(false));}
    internal static WebcamFormat[] ParseFormats(string text)
    {
        const string number=@"[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?";
        var list=new List<WebcamFormat>();
        foreach(Match m in Regex.Matches(text,$@"(?<kind>vcodec|pixel_format)=(?<format>\w+)\s+min s=(?<w>\d+)x(?<h>\d+) fps=(?<fps>{number}) max s=(?<mw>\d+)x(?<mh>\d+) fps=(?<mfps>{number})(?=\s|$)"))
        {
            string min=m.Groups["fps"].Value,max=m.Groups["mfps"].Value;
            double low=WebcamFormat.ParseRate(min),high=WebcamFormat.ParseRate(max);
            if(!int.TryParse(m.Groups["w"].Value,out int w)||!int.TryParse(m.Groups["h"].Value,out int h)||
                !int.TryParse(m.Groups["mw"].Value,out int mw)||!int.TryParse(m.Groups["mh"].Value,out int mh))continue;
            string kind=m.Groups["kind"].Value,encoding=m.Groups["format"].Value;
            (string Min,string Max)? range=w==mw&&h==mh&&low>0&&high>low?(min,max):null;
            bool fixedRate=w==mw&&h==mh&&low==high;
            if(low>0)list.Add(new WebcamFormat(kind,encoding,w,h,min){RateRange=range,AdvertisedFixedRate=fixedRate});
            if(high>0)list.Add(new WebcamFormat(kind,encoding,mw,mh,max){RateRange=range,AdvertisedFixedRate=fixedRate});
        }
        return list.GroupBy(f=>f.Id).Select(group=>
        {
            var reported=group.Where(f=>f.RateRange.HasValue).Select(f=>f.RateRange.GetValueOrDefault()).ToArray();
            return group.First() with
            {
                RateRange=reported.Length==0?null:(reported.MinBy(r=>WebcamFormat.ParseRate(r.Min)).Min,reported.MaxBy(r=>WebcamFormat.ParseRate(r.Max)).Max),
                AdvertisedFixedRate=group.Any(f=>f.AdvertisedFixedRate)
            };
        }).ToArray();
    }
    internal static void AddInputOptions(List<string> args,WebcamFormat? format)
    {
        if(format is null)return;
        args.AddRange(["-video_size",$"{format.Width}x{format.Height}","-framerate",format.Fps,format.Kind=="vcodec"?"-vcodec":"-pixel_format",format.Encoding]);
    }
    internal static async Task<(Process Process,Task<string> Error,WebcamFormat? Format,byte[]? FirstFrame)> OpenInput(
        string executable,WebcamDevice device,WebcamFormat? format,Func<WebcamFormat?,string[]> output,int frameBytes,CancellationToken token,
        IReadOnlyList<WebcamFormat>? available=null,bool waitForFirstFrame=false,byte[]? firstBuffer=null,int? targetFps=null,bool settingsPreview=false)
    {
        (Process Process,Task<string> Error,WebcamFormat? Format,byte[]? FirstFrame) Start(WebcamFormat? chosen)
        {
            token.ThrowIfCancellationRequested();
            var args=new List<string>{"-hide_banner","-loglevel","error","-f","dshow","-rtbufsize","32M"};
            AddInputOptions(args,chosen);
            args.AddRange(["-i","video="+device.Id]);
            args.AddRange(output(chosen));
            var process=Process.Start(StartInfo(executable,args))??throw new IOException(L.T("webcam.disconnected"));
            return (process,WebcamRawFrames.ReadTail(process.StandardError),chosen,null);
        }

        WebcamFormat?[] candidates=format is null?new WebcamFormat?[]{null}:WebcamFormatSelection.InputCandidates(format,available,targetFps).ToArray();
        if(!waitForFirstFrame&&candidates.Length==1)return Start(format);
        InputRetryKey? retryKey=available is not null&&format is not null&&candidates.Length>1
            ?new(ToolKey(executable),device.Id,format.Id,targetFps,settingsPreview):null;
        if(retryKey is {} retry)candidates=RetryOrder(retry,candidates);
        byte[] first=firstBuffer??new byte[frameBytes];
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(WebcamFrameHub.FirstFrameTimeout);
        IOException? failure=null;
        foreach(var candidate in candidates)
        {
            token.ThrowIfCancellationRequested();
            if(timeout.IsCancellationRequested)break;
            var input=Start(candidate);
            bool accepted=false;
            try
            {
                await input.Process.StandardOutput.BaseStream.ReadExactlyAsync(first,timeout.Token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if(retryKey is {} key)
                {
                    lock(inputRetryGate)
                        if(timedOutInputs.TryGetValue(key,out var previous)&&previous.Format==candidate?.Id)
                            timedOutInputs.Remove(key);
                }
                accepted=true;
                return (input.Process,input.Error,candidate,first);
            }
            catch(IOException error)when(!token.IsCancellationRequested){failure=error;}
            catch(OperationCanceledException)when(!token.IsCancellationRequested)
            {
                if(retryKey is {} key&&candidate is not null)RememberInputTimeout(key,candidate.Id);
                throw new TimeoutException(L.T("webcam.noFrames"));
            }
            finally{if(!accepted)await CloseInput(input.Process,input.Error).ConfigureAwait(false);}
            if(input.Error.IsCompletedSuccessfully&&input.Error.Result.Length>0)
                failure=new IOException(input.Error.Result,failure);
        }
        if(timeout.IsCancellationRequested)throw new TimeoutException(L.T("webcam.noFrames"));
        throw new IOException(L.T("webcam.disconnected")+" "+failure?.Message,failure);
    }
    internal static async Task CloseInput(Process process,Task<string> log)
    {
        try
        {
            if(!process.HasExited)process.Kill();
            await process.WaitForExitAsync().ConfigureAwait(false);
            await log.ConfigureAwait(false);
        }
        catch(Exception error)when(error is InvalidOperationException or System.ComponentModel.Win32Exception or IOException){}
        finally{process.Dispose();}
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
    readonly CancellationTokenSource stop=new();bool disposed;
    public Task Completion{get;}
    internal static Size OutputSize(WebcamFormat? format,bool native)
    {
        if(native&&format is not null)return new(format.Width,format.Height);
        return new(Width,format is null?Height:Math.Max(2,((int)Math.Round((double)Width*format.Height/format.Width)+1)/2*2));
    }
    internal static string PreviewFilter(Size size,bool native,double rate=0)
    {
        bool capRate=rate<=0||rate>15;
        if(native)return capRate?"fps=15":"";
        string scale=$"scale={size.Width}:{size.Height}";
        return capRate?"fps=15,"+scale:scale;
    }
    internal WebcamPreviewStream(string executable,WebcamDevice device,WebcamFormat? format,Action<byte[]> frame,Action<string> failed,bool native=false)
        :this(executable,device,format,frame,null,failed,native,null,null){}
    internal static WebcamPreviewStream OpenReusable(string executable,WebcamDevice device,WebcamFormat? format,
        Action<WebcamPreviewFrame> frame,Action<string> failed,bool native,IReadOnlyList<WebcamFormat>? available,Action<WebcamFormat?> opened,int targetFps)
        =>new(executable,device,format,null,frame,failed,native,available,opened,targetFps);
    WebcamPreviewStream(string executable,WebcamDevice device,WebcamFormat? format,Action<byte[]>? frame,
        Action<WebcamPreviewFrame>? ownedFrame,Action<string> failed,bool native,IReadOnlyList<WebcamFormat>? available,Action<WebcamFormat?>? opened,int? targetFps=null)
    {
        native&=format is not null;
        var size=OutputSize(format,native);
        FrameWidth=size.Width;FrameHeight=size.Height;
        int frameBytes=checked(FrameWidth*FrameHeight*4);
        if(frameBytes<=0||frameBytes>256*1024*1024)throw new IOException(L.T("webcam.recordFormat"));
        Completion=Task.Run(async()=>
        {
            Process? process=null;Task<string>? log=null;byte[]? first=null;
            var buffers=ownedFrame is not null?new WebcamPreviewBuffers(frameBytes):null;
            WebcamPreviewFrame? firstOwned=null;
            try
            {
                if(buffers is not null)firstOwned=await buffers.Rent(stop.Token).ConfigureAwait(false);
                WebcamFormat? actual;
                string[] Output(WebcamFormat? chosen)
                {
                    string filter=PreviewFilter(size,native,chosen?.Rate??0);
                    string[] rawOutput=["-fps_mode","passthrough","-pix_fmt","bgra","-f","rawvideo","pipe:1"];
                    return filter.Length==0?["-an",..rawOutput]:["-an","-vf",filter,..rawOutput];
                }
                (process,log,actual,first)=await WebcamCatalog.OpenInput(executable,device,format,
                    Output,frameBytes,stop.Token,
                    available,waitForFirstFrame:true,firstBuffer:firstOwned?.Pixels,targetFps:targetFps,settingsPreview:true).ConfigureAwait(false);
                if(!stop.IsCancellationRequested)opened?.Invoke(actual);
                byte[]? readBuffer=buffers is null&&native?first:null;
                using var frameTimeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                var frameLimit=TimeSpan.FromMilliseconds(Math.Min(uint.MaxValue-1,
                    WebcamFrameHub.CaptureTimeoutSeconds(actual?.Rate??0)*1000));
                async ValueTask ReadFrame(byte[] pixels)
                {
                    frameTimeout.CancelAfter(frameLimit);
                    await process.StandardOutput.BaseStream.ReadExactlyAsync(pixels,frameTimeout.Token).ConfigureAwait(false);
                    frameTimeout.CancelAfter(Timeout.InfiniteTimeSpan);
                }
                while(!stop.IsCancellationRequested)
                {
                    if(buffers is null)
                    {
                        byte[] bytes=first??readBuffer??new byte[frameBytes];
                        if(first is null)await ReadFrame(bytes).ConfigureAwait(false);
                        first=null;
                        frame!(bytes);
                        continue;
                    }
                    var owned=firstOwned??await buffers.Rent(stop.Token).ConfigureAwait(false);
                    try
                    {
                        if(firstOwned is null)await ReadFrame(owned.Pixels).ConfigureAwait(false);
                        firstOwned=null;first=null;
                        ownedFrame!(owned);
                    }
                    catch{owned.Dispose();throw;}
                }
            }
            catch(OperationCanceledException){if(!stop.IsCancellationRequested)failed(L.T("webcam.disconnected"));}
            catch(EndOfStreamException e)
            {
                if(!stop.IsCancellationRequested&&log is not null)
                {
                    string message;
                    try{message=await log.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);}
                    catch(TimeoutException){message=e.Message;}
                    if(!stop.IsCancellationRequested)failed(message);
                }
            }
            catch(Exception e){if(!stop.IsCancellationRequested)failed(e.Message);}
            finally
            {
                firstOwned?.Dispose();
                if(process is not null&&log is not null)await WebcamCatalog.CloseInput(process,log).ConfigureAwait(false);
            }
        });
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;stop.Cancel();
        _=Completion.ContinueWith(_=>stop.Dispose(),TaskScheduler.Default);
    }
}
