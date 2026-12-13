using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class HdrOverlayValidation
{
    internal sealed record Result(string Directory,bool Passed);
    internal static byte[] Solid(Size size,float r=4,float g=2,float b=.5f)
    {var data=new Half[checked(size.Width*size.Height*4)];for(int i=0;i<data.Length;i+=4){data[i]=(Half)r;data[i+1]=(Half)g;data[i+2]=(Half)b;data[i+3]=(Half)1;}return MemoryMarshal.AsBytes(data.AsSpan()).ToArray();}
    static float At(byte[] data,Size size,int x,int y,int c=0)=>(float)MemoryMarshal.Cast<byte,Half>(data.AsSpan())[(y*size.Width+x)*4+c];
    internal static async Task<Result> RunAsync(string toolsFolder,string outputRoot,bool ffv1=false,string ffv1Chroma="420",string ffv1Encoder="CPU",string? ffv1Device=null)
    {
        string tools=Path.GetFullPath(toolsFolder),directory=Path.Combine(Path.GetFullPath(outputRoot),(ffv1?$"FFV1-HDR-{ffv1Encoder}-{ffv1Chroma}-":"HDR-OVERLAYS-")+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(directory);
        var tests=new List<object>();var errors=new List<string>();int checks=0;
        void Require(bool value,string message){checks++;if(!value)throw new IOException(message);}
        async Task Case(string name,Func<Task> run){try{await run();tests.Add(new{name,passed=true});}catch(Exception e){tests.Add(new{name,passed=false,error=e.ToString()});errors.Add(name+": "+e.Message);}}
        var size=new Size(160,120);
        await Case("Windows SDR reference white or explicit fallback",()=>{using var composer=new HdrOverlayComposer();double nits=composer.ReferenceWhite(Screen.PrimaryScreen!.Bounds.Location);Require(double.IsFinite(nits)&&nits>0&&nits<=10000,"invalid monitor white level/fallback");return Task.CompletedTask;});
        await Case("linear light and reference white",()=>
        {
            foreach(double white in new[]{80.0,203.0,400.0})
            {
                var frame=Solid(size);var original=(byte[])frame.Clone();byte[] red=[0,0,255,128];HdrLayerBlend.Raster(frame,size,red,new Size(1,1),new Point(10,10),white);
                float expected=(float)(white/80*128/255+4*127/255.0);Require(Math.Abs(At(frame,size,10,10)-expected)<.008,"linear red blend failed");Require(Math.Abs(At(frame,size,10,10,1)-2*127/255f)<.002,"green background was clipped/gamma blended");Require(frame.AsSpan(0,10*8).SequenceEqual(original.AsSpan(0,10*8)),"untouched pixels changed");
            }
            Require(Math.Abs(HdrLayerBlend.Linear(128)-.21586)<.0001,"sRGB transfer function");
            var clipped=Solid(size);HdrLayerBlend.Raster(clipped,size,[255,0,0,255,0,255,0,255],new Size(2,1),new Point(-1,0),80);Require(At(clipped,size,0,0)==0&&At(clipped,size,0,0,1)==1,"negative clipping/channel order");
            var clear=Solid(size);var held=(byte[])clear.Clone();HdrLayerBlend.Raster(clear,size,[200,40,20,0],new Size(1,1),Point.Empty,80);Require(clear.SequenceEqual(held),"transparent layer modified HDR");return Task.CompletedTask;
        });
        await Case("cursor alpha and monochrome inversion",()=>
        {
            var frame=Solid(new Size(3,1),.25f,.25f,.25f);HdrLayerBlend.CursorPair(frame,new Size(3,1),[0,0,0,255,0,0,0,255,255,255,255,255],[255,255,255,255,0,0,0,255,0,0,0,255],new Size(3,1),Point.Empty,80);
            Require(At(frame,new Size(3,1),0,0)==.25f,"transparent cursor pixel");Require(At(frame,new Size(3,1),1,0)==0,"black cursor pixel");Require(At(frame,new Size(3,1),2,0)==.75f,"invert cursor pixel");
            var baseFrame=Solid(size);HdrCursorRenderer.Composite(baseFrame,size,Point.Empty,new(new Point(40,40),Cursors.Arrow.Handle,true,[],Stopwatch.GetTimestamp()),150,203);Require(!baseFrame.SequenceEqual(Solid(size)),"stock cursor did not render");Require(At(baseFrame,size,159,119)==4,"cursor changed distant HDR pixel");return Task.CompletedTask;
        });
        await Case("text outlines shadows transparency and clipping",()=>
        {
            using var text=new TextOverlayRenderer(new("HDR",FontSize:28,Color:Color.Red.ToArgb(),OutlineColor:Color.Yellow.ToArgb(),Outline:2,Shadow:3,Transparency:40,X:0,Y:0));var frame=Solid(size);text.CompositeHdr(frame,size,203);Require(!frame.SequenceEqual(Solid(size)),"text missing");Require(At(frame,size,159,119)==4,"text clipped HDR outside raster");
            using var hidden=new TextOverlayRenderer(text.Options with{Transparency=100});var unchanged=Solid(size);hidden.CompositeHdr(unchanged,size,203);Require(unchanged.SequenceEqual(Solid(size)),"fully transparent text changed frame");return Task.CompletedTask;
        });
        await Case("drawing cache clear undo redo and partial erase",()=>
        {
            var doc=new DrawingDocument();doc.SetEnabled(true);doc.Commit(new(DrawingTool.Line,[new(.1f,.5f),new(.9f,.5f)],new(Color.Red.ToArgb(),6)));using var renderer=new DrawingFrameRenderer();var frame=Solid(size);renderer.CompositeHdr(frame,size,doc.Snapshot,80);Require(At(frame,size,80,60)<1.01&&At(frame,size,80,60,1)<.01,"drawing missing");
            doc.CommitErase([new(.5f,.5f)],20,size);frame=Solid(size);renderer.CompositeHdr(frame,size,doc.Snapshot,80);Require(At(frame,size,80,60)==4&&At(frame,size,35,60)<1.01,"partial eraser wrong");
            doc.Clear();frame=Solid(size);renderer.CompositeHdr(frame,size,doc.Snapshot,80);Require(frame.SequenceEqual(Solid(size)),"cleared drawing reappeared");doc.Undo();frame=Solid(size);renderer.CompositeHdr(frame,size,doc.Snapshot,80);Require(!frame.SequenceEqual(Solid(size)),"undo missing");doc.Redo();frame=Solid(size);renderer.CompositeHdr(frame,size,doc.Snapshot,80);Require(frame.SequenceEqual(Solid(size)),"redo clear missing");return Task.CompletedTask;
        });
        await Case("mouse highlight and clicks",()=>
        {
            using var painter=new HdrOverlayComposer(_=>80);var options=new MouseEffectOptions(Highlight:true,HighlightSize:40,Red:255,Green:0,Blue:0,Opacity:50,Left:new(Enabled:true,Shape:"Disc",Animation:"None"));long now=Stopwatch.GetTimestamp();var frame=Solid(size);painter.Effects(frame,size,Point.Empty,options,new(new Point(40,80),IntPtr.Zero,true,[new(new Point(100,80),0,now)],now),80);Require(At(frame,size,40,80)<4&&At(frame,size,100,80)<4,"highlight or click missing");Require(At(frame,size,159,0)==4,"mouse effects changed distant HDR");return Task.CompletedTask;
        });
        foreach(int percent in new[]{50,150})await Case("webcam crop effects and bounds "+percent,async()=>
        {
            var s=Config(directory,"camera"+percent,tools,"CPU","mkv");s.Area=new(0,0,160,120);s.WebcamSize=percent;s.WebcamHeightSize=percent;s.WebcamCropRegion=new(.25f,.25f,.5f,.5f);s.WebcamBlur=2;s.WebcamMosaic=4;
            using var camera=WebcamOverlayRecording.Prepare(s,_=>new Camera());var sdr=new byte[160*120*4];camera.Composite(sdr);var hdr=Solid(size);camera.CompositeHdr(hdr,80);int covered=0;
            for(int y=0;y<120;y++)for(int x=0;x<160;x++){int i=(y*160+x)*4;if(sdr[i+3]==255){covered++;for(int c=0;c<3;c++)Require(Math.Abs(At(hdr,size,x,y,c)-HdrLayerBlend.Linear(sdr[i+2-c]))<.001,"camera conversion/crop changed");}else Require(At(hdr,size,x,y)==4,"camera altered outside bounds");}
            Require(covered>0,"camera invisible");await camera.StopAsync();
        });
        await Case("camera failure leaves HDR screen running",async()=>
        {
            var s=Config(directory,"camera-failure",tools,"CPU","mkv");s.Webcam=true;var warnings=new ConcurrentQueue<string>();using var companion=new LiveWebcamCompanion(s,Path.Combine(directory,"failure"),_=>new Camera(3),warnings.Enqueue);companion.Begin(()=>TimeSpan.Zero);
            var wait=Stopwatch.StartNew();while(warnings.IsEmpty&&wait.Elapsed.TotalSeconds<2){var probe=Solid(s.Area.Size);companion.CompositeHdr(probe,80);await Task.Delay(20);}
            Require(warnings.Count==1,"camera failure was not reported exactly once");var frame=Solid(s.Area.Size);Require(!companion.CompositeHdr(frame,80)&&frame.SequenceEqual(Solid(s.Area.Size)),"failed camera changed HDR background");await companion.StopAsync();
        });
        foreach(string vendor in ffv1?new[]{ffv1Encoder}:new[]{"CPU","AMD"})foreach(string container in ffv1?new[]{"mkv"}:new[]{"mp4","mkv"})await Case("production HDR overlays "+vendor+" "+container,async()=>
        {
            var s=Config(directory,vendor+"-"+container,tools,vendor,container);
            if(ffv1)
            {
                s.Codec="FFV1";s.Ffv1Hdr=true;s.Ffv1HdrChroma=HdrFfv1Options.Chroma(ffv1Chroma);s.FpsDisplayMode=2;s.Ffv1PreserveScRgb=ffv1Chroma=="FP16";
                if(ffv1Device is not null)
                {
                    var devices=await Ffv1VulkanDevices.Discover(s);
                    var device=devices.Single(item=>item.Index==ffv1Device);
                    s.Ffv1VulkanDevice=device.Key;
                    Require(Ffv1VulkanDevices.Resolve(s)==ffv1Device,$"Vulkan GPU {device.Name} was not selected");
                }
                s.Save();
                var loaded=new Settings(s.ConfigPath);
                Require(loaded.Ffv1Hdr&&loaded.Ffv1PreserveScRgb==s.Ffv1PreserveScRgb&&loaded.Ffv1HdrChroma==s.Ffv1HdrChroma&&loaded.Ffv1VulkanDevice==s.Ffv1VulkanDevice,"FFV1 HDR was not saved");
                var preset=RecordingPreset.Capture("FFV1 HDR",s).Draft(new Settings(s.ConfigPath+"-preset"));
                Require(preset.Ffv1Hdr&&preset.Ffv1PreserveScRgb==s.Ffv1PreserveScRgb&&preset.Ffv1HdrChroma==s.Ffv1HdrChroma&&preset.Ffv1VulkanDevice==s.Ffv1VulkanDevice,"FFV1 HDR was not restored from a preset");
                Require(!HdrFfv1Options.Available(new Settings(s.ConfigPath){Container="avi"}),"FFV1 HDR incorrectly enabled for AVI");
            }
            s.TextOverlayEnabled=true;s.TextOverlay=new("HDR",FontSize:18,Color:Color.White.ToArgb(),Shadow:1,X:0,Y:0);s.MouseEffects=new(Highlight:true,HighlightSize:32);s.Cursor=true;s.Webcam=true;s.Drawing.SetEnabled(true);s.Drawing.Commit(new(DrawingTool.Line,[new(.1f,.5f),new(.9f,.5f)],new(Color.Red.ToArgb(),6)));
            AudioCaptureSession? audio=null;using var session=new DirectRecordingSession(s,()=>new Pattern(s.Area.Size),(ss,p)=>audio=new AudioCaptureSession(ss,p,[WaveFormat.CreateIeeeFloatWaveFormat(48000,2)]),_=>new Camera(),validateHdrMonitor:false);session.HdrWhiteForTest=_=>80;
            session.MouseFrame=()=>new(new Point(40,140),Cursors.Arrow.Handle,true,[],Stopwatch.GetTimestamp());var samples=new ConcurrentQueue<(float Line,float Camera)>();byte[]? firstFp16=null;
            session.HdrComposedFrame=frame=>
            {
                samples.Enqueue((At(frame,s.Area.Size,220,90),At(frame,s.Area.Size,300,160)));
                if(s.Ffv1PreserveScRgb&&firstFp16 is null)firstFp16=HdrColorPipeline.PreserveScRgb(frame,s.Area.Size);
            };
            var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();using var cancel=new CancellationTokenSource();var feed=Task.Run(async()=>{int n=0;while(!cancel.IsCancellationRequested){var tone=new float[960*2];for(int i=0;i<960;i++,n++)tone[i*2]=tone[i*2+1]=(float)(.1*Math.Sin(2*Math.PI*440*n/48000));audio!.FeedForTest(0,MemoryMarshal.AsBytes(tone.AsSpan()).ToArray());await Task.Delay(20);}});
            await Task.Delay(400);Require(samples.Any(p=>p.Line<1.1f),"drawing not present in captured HDR");Require(samples.Any(p=>p.Camera<1.1f),"camera was not ready/composited");s.Drawing.Clear();session.SetWebcamInput(false);session.SetTextOverlay(false);session.SetCursorCapture(false);await Task.Delay(150);samples.Clear();await Task.Delay(150);Require(samples.Count>0&&samples.All(p=>p.Line==4&&p.Camera==4),"cleared/off layers reappeared");
            session.TogglePause();double paused=session.Elapsed.TotalSeconds;await Task.Delay(150);Require(Math.Abs(session.Elapsed.TotalSeconds-paused)<.025,"pause leaked");session.TogglePause();session.SetWebcamInput(true);session.SetTextOverlay(true);session.SetCursorCapture(true);await Task.Delay(250);session.Stop();cancel.Cancel();await feed;var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(45));if(!result.Item1)throw new IOException(result.Item2);
            string file=Directory.GetFiles(s.OutputFolder,"*."+container).Single();if(ffv1)
            {
                string tags=await HdrAmdValidation.Run(tools,directory,"ffv1-tags","ffprobe.exe",["-v","error","-select_streams","v:0","-count_frames","-show_entries","stream=codec_name,pix_fmt,color_range,color_space,color_transfer,color_primaries,nb_read_frames","-of","json",file]);
                using var probe=JsonDocument.Parse(tags);
                var stream=probe.RootElement.GetProperty("streams")[0];
                Require(stream.GetProperty("codec_name").GetString()=="ffv1"&&stream.GetProperty("pix_fmt").GetString()==HdrFfv1Options.PixelFormat(s),"FFV1 HDR pixel format lost");
                bool fp16=HdrFfv1Options.UsesFp16(s),rgb=fp16||HdrFfv1Options.UsesRgb(s);
                Require(stream.GetProperty("color_range").GetString()==(rgb?"pc":"tv")&&stream.GetProperty("color_space").GetString()==(rgb?"gbr":"bt2020nc")&&stream.GetProperty("color_transfer").GetString()==(fp16?"linear":"smpte2084")&&stream.GetProperty("color_primaries").GetString()==(fp16?"bt709":"bt2020"),"FFV1 HDR color tags lost");
                Require(int.Parse(stream.GetProperty("nb_read_frames").GetString()!)>10,"FFV1 HDR frame count too low");
            }
            else
            {
                var observed=await HdrAmdValidation.InspectWithMetadata(tools,directory,vendor+container,file,HdrRecordingOptions.Metadata);
                Require(observed.Main10&&observed.FrameHdrTags&&observed.StreamHdrTags&&observed.MasteringWithinTolerance&&observed.Frames>10,"HDR output tags/frame count lost");
            }
            string raw=Path.Combine(directory,vendor+container+".yuv");await HdrAmdValidation.Run(tools,directory,vendor+container+"-pixels","ffmpeg.exe",["-v","error","-i",file,"-frames:v","1","-pix_fmt",ffv1?HdrFfv1Options.PixelFormat(s):"yuv420p10le","-f","rawvideo",raw]);var actual=File.ReadAllBytes(raw);
            if(s.Ffv1PreserveScRgb)Require(firstFp16 is not null&&actual.AsSpan().SequenceEqual(firstFp16),"Recorded scRGB frame differs from the composed FP16 source");
            var baseFrame=Solid(s.Area.Size);var reference=s.Ffv1PreserveScRgb?HdrColorPipeline.PreserveScRgb(baseFrame,s.Area.Size):HdrFfv1Options.UsesRgb(s)?HdrColorPipeline.RgbPqFromScRgb(baseFrame,s.Area.Size):HdrRecordingOptions.Convert(baseFrame,s.Area.Size,false,HdrFfv1Options.Uses444(s));int offset=(178*320+2)*2;Require(Math.Abs(BinaryPrimitives.ReadUInt16LittleEndian(actual.AsSpan(offset))-BinaryPrimitives.ReadUInt16LittleEndian(reference.AsSpan(offset)))<24,"encoded HDR background was clipped to SDR");
            await HdrAmdValidation.Run(tools,directory,vendor+container+"-full-decode","ffmpeg.exe",["-v","error","-xerror","-err_detect","crccheck","-i",file,"-f","null","-"]);
            await HdrAmdValidation.Run(tools,directory,vendor+container+"-seek","ffmpeg.exe",["-v","error","-ss","0.3","-i",file,"-f","null","-"]);
            string sound=Path.Combine(directory,vendor+container+".f32");await HdrAmdValidation.Run(tools,directory,vendor+container+"-audio","ffmpeg.exe",["-v","error","-i",file,"-map","0:a:0","-ac","1","-ar","48000","-f","f32le",sound]);var soundBytes=File.ReadAllBytes(sound);var wave=MemoryMarshal.Cast<byte,float>(soundBytes.AsSpan());double rms=0;foreach(float f in wave)rms+=f*f;Require(Math.Sqrt(rms/wave.Length)>.02&&Math.Abs(wave.Length/48000.0-session.Elapsed.TotalSeconds)<.15,"audio sync/tone failed");
        });
        if(ffv1&&ffv1Chroma=="444")await Case("4:4:4 scRGB conversion CPU/GPU",()=>
        {
            var resolution=new Size(128,72);
            byte[] source=Solid(resolution);
            var rgba=MemoryMarshal.Cast<byte,Half>(source.AsSpan());
            rgba[0]=(Half)0.25;rgba[1]=(Half)3;rgba[2]=(Half)1;
            byte[] cpu=HdrRecordingOptions.Convert(source,resolution,false,true);
            int chroma=resolution.Width*resolution.Height*2;
            Require(cpu.Length==resolution.Width*resolution.Height*6,"4:4:4 plane lengths invalid");
            Require(BinaryPrimitives.ReadUInt16LittleEndian(cpu.AsSpan(chroma))!=BinaryPrimitives.ReadUInt16LittleEndian(cpu.AsSpan(chroma+2)),"Adjacent chroma samples were averaged");
            foreach(var adapter in GpuInventory.Enumerate().Adapters.Where(a=>a.VendorId is 0x1002 or 0x10de))
            {
                using var gpu=new HdrColorConverter(resolution,"GPU",adapterId:adapter.Id,fullChroma:true);
                byte[] result=gpu.Convert(source);
                int maxError=0;
                for(int i=0;i<result.Length;i+=2)
                    maxError=Math.Max(maxError,Math.Abs(BinaryPrimitives.ReadUInt16LittleEndian(cpu.AsSpan(i))-BinaryPrimitives.ReadUInt16LittleEndian(result.AsSpan(i))));
                Require(gpu.ActualMode=="GPU"&&maxError<=1,$"{adapter.Name}: 4:4:4 color conversion mismatch ({maxError})");
            }
            return Task.CompletedTask;
        });
        var throughput=new List<object>();
        if(ffv1&&ffv1Chroma=="420")foreach(var resolution in new[]{new Size(1920,1080),new Size(3840,2160)})
            await Case($"FFV1 HDR throughput {resolution.Width}x{resolution.Height}",async()=>
            {
                var s=Config(directory,"performance-"+resolution.Width,tools,ffv1Encoder,"mkv");
                s.Codec="FFV1";s.Ffv1Hdr=true;s.Fps=60;s.Cursor=false;s.Mode="화면만";s.SystemAudio=false;
                s.Area=new(0,0,resolution.Width,resolution.Height);
                using var session=new DirectRecordingSession(s,()=>new MovingPattern(resolution),validateHdrMonitor:false);
                var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);
                session.Completed+=(ok,value)=>done.TrySetResult((ok,value));
                session.Start();
                await Task.Delay(2500);
                session.Stop();
                var observed=await done.Task.WaitAsync(TimeSpan.FromSeconds(60));
                Require(observed.Item1,observed.Item2);
                var file=Directory.GetFiles(s.OutputFolder,"*.mkv").Single();
                throughput.Add(new{resolution=$"{resolution.Width}x{resolution.Height}",seconds=session.Elapsed.TotalSeconds,
                    acceptedFrames=session.Frames,acceptedFps=session.Frames/session.Elapsed.TotalSeconds,bytes=new FileInfo(file).Length});
            });
        File.WriteAllText(Path.Combine(directory,"result.json"),JsonSerializer.Serialize(new{passed=errors.Count==0,checks,tests,errors,throughput,actualHdrDesktopVerified=false,physicalWebcamVerified=false,uiTestsRun=false},new JsonSerializerOptions{WriteIndented=true}));return new(directory,errors.Count==0);
    }
    static Settings Config(string dir,string name,string tools,string vendor,string container)=>new(Path.Combine(dir,name+".ini")){H265Hdr=true,Codec="HEVC",EncodingMode="Direct",DirectEncoder=vendor,H265SoftwareEncoder="x265",CaptureApi="DesktopDuplication",CaptureTarget="Rectangle",Area=new(0,0,320,180),Fps=20,FixedFps=true,Quality=75,Container=container,ToolsFolder=tools,OutputFolder=Path.Combine(dir,name),Mode="화면+소리",SystemAudio=true,Microphone=false,AudioCompressionTiming="During",SampleRate=48000,WebcamSaveMode="Overlay",WebcamSize=30,WebcamHeightSize=30,WebcamX=1,WebcamY=1};
    sealed class Pattern(Size size):DirectRecordingSession.IFrameSource{readonly byte[] data=Solid(size);public int Read(byte[] pixels){data.CopyTo(pixels,0);Thread.Sleep(3);return 1;}public void MoveTo(Point p){}public void Dispose(){}}
    sealed class MovingPattern(Size size):DirectRecordingSession.IFrameSource
    {
        readonly byte[] source=Solid(size);int frame;
        public int Read(byte[] pixels){source.CopyTo(pixels,0);pixels[(frame++%size.Width)*8+1]=0x3c;return 1;}
        public void MoveTo(Point p){}
        public void Dispose(){}
    }
    sealed class Camera(int failAfter=int.MaxValue):IWebcamFrames{int count;public int Width=>64;public int Height=>48;public int Fps=>30;public async Task Read(byte[] pixels,CancellationToken token){await Task.Delay(20,token).ConfigureAwait(false);if(count++>=failAfter)throw new IOException("Synthetic camera disconnect");for(int y=0;y<Height;y++)for(int x=0;x<Width;x++){int i=(y*Width+x)*4;pixels[i]=(byte)(x*3);pixels[i+1]=(byte)(80+y*3);pixels[i+2]=50;pixels[i+3]=0;}}public void Dispose(){}}
}
