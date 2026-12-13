using System.Collections.Concurrent;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class HdrVp9OverlayValidation
{
    internal sealed record Result(string Directory,bool Passed);
    internal static async Task<Result> RunAsync(string toolsFolder,string outputRoot)
    {
        string tools=Path.GetFullPath(toolsFolder),root=Path.Combine(Path.GetFullPath(outputRoot),"VP9-HDR-OVERLAYS-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(root);var tests=new List<object>();
        async Task Case(string name,Func<Task<object>> run){try{tests.Add(new{name,passed=true,detail=await run()});}catch(Exception e){tests.Add(new{name,passed=false,error=e.ToString()});}}
        foreach(string container in new[]{"mp4","webm","mkv"})foreach(string timing in new[]{"During","After"})foreach(int percent in new[]{50,150})await Case(container+timing+percent,()=>Record(root,tools,container,timing,percent));
        foreach(string container in new[]{"mp4","webm","mkv"})await Case("HDR advanced apply probe "+container,async()=>{var s=Config(root,tools,"probe"+container,container);await HdrVp9Probe.Check(s);return new{container};});
        await Case("reserved-header metadata keeps packet data and indexes",async()=>
        {
            string file=Path.Combine(root,"metadata.mkv");await Run(tools,root,"create-metadata-fixture","ffmpeg.exe",["-v","error","-f","lavfi","-i","testsrc2=size=96x64:rate=20","-f","lavfi","-i","sine=sample_rate=48000","-t","1.2","-c:v","libvpx-vp9","-deadline","realtime","-cpu-used","8","-c:a","libopus","-metadata_header_padding","4096","-reserve_index_space","4096",file]);
            string before=await Run(tools,root,"packets-before","ffprobe.exe",["-v","error","-show_packets","-show_data_hash","sha256","-of","json",file]);long length=new FileInfo(file).Length;
            HdrMatroskaMetadata.Apply(file,HdrRecordingOptions.Metadata);string after=await Run(tools,root,"packets-after","ffprobe.exe",["-v","error","-show_packets","-show_data_hash","sha256","-of","json",file]);if(before!=after||length!=new FileInfo(file).Length)throw new IOException("Packet data, timestamps or offsets changed.");
            var hash=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file));HdrMatroskaMetadata.Apply(file,HdrRecordingOptions.Metadata);if(!hash.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file))))throw new IOException("Metadata update is not idempotent.");await Run(tools,root,"metadata-decode","ffmpeg.exe",["-v","error","-err_detect","crccheck","-xerror","-i",file,"-f","null","-"]);return new{sameFileLength=true,samePacketPayloadTimestampsAndOffsets=true,idempotent=true};
        });
        await Case("invalid metadata targets are untouched",async()=>
        {
            foreach(string name in new[]{"truncated","not-vp9","no-padding"})
            {
                string file=Path.Combine(root,name+".mkv");if(name=="truncated")File.WriteAllBytes(file,[0x1a,0x45,0xdf]);else await Run(tools,root,name+"-create","ffmpeg.exe",["-v","error","-f","lavfi","-i","testsrc2=size=32x32:rate=10","-t","0.4","-c:v",name=="not-vp9"?"ffv1":"libvpx-vp9","-metadata_header_padding",name=="no-padding"?"0":"4096",file]);
                byte[] hash=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file));bool rejected=false;try{HdrMatroskaMetadata.Apply(file,HdrRecordingOptions.Metadata);}catch(Exception error)when(error is InvalidDataException or EndOfStreamException){rejected=true;}if(!rejected||!hash.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file))))throw new IOException("Bad metadata target was modified: "+name);
            }return new{rejectedFiles=3};
        });
        await Case("synthetic 720p processing sample",async()=>
        {
            var s=Config(root,tools,"performance","webm");s.Area=new(0,0,1280,720);s.Fps=30;var pixels=HdrOverlayValidation.Solid(s.Area.Size);var time=Stopwatch.StartNew();byte[] frame=HdrRecordingOptions.Convert(pixels,s.Area.Size,false);double convertMs=time.Elapsed.TotalMilliseconds;string file=Path.Combine(root,"performance.webm");time.Restart();await using(var writer=new HdrVp9Writer(Path.Combine(tools,"ffmpeg.exe"),file,s)){for(int i=0;i<24;i++)await writer.WriteFrameAsync(frame);await writer.CompleteAsync();}double seconds=time.Elapsed.TotalSeconds;return new{size="1280x720",singleCpuConversionMs=convertMs,preparedYuvFramesEncoded=24,encodeAndMetadataSeconds=seconds,preparedFrameEncodingFps=24/seconds,screenCaptureMeasured=false,realTimeGuarantee=false};
        });
        bool passed=tests.All(x=>(bool)x.GetType().GetProperty("passed")!.GetValue(x)!);File.WriteAllText(Path.Combine(root,"result.json"),JsonSerializer.Serialize(new{passed,tests,actualHdrMonitorVerified=false,actualCaptureApisVerified=false,physicalWebcamVerified=false,uiTestsRun=false},new JsonSerializerOptions{WriteIndented=true}));return new(root,passed);
    }
    static Settings Config(string root,string tools,string name,string container)=>new(Path.Combine(root,name+".ini")){Vp9Hdr=true,Codec="VP9",DirectEncoder="CPU",EncodingMode="Direct",Container=container,CaptureTarget="Rectangle",CaptureApi="DesktopDuplication",Area=new(0,0,320,180),Fps=20,FixedFps=true,Quality=90,ToolsFolder=tools,OutputFolder=Path.Combine(root,name),SystemAudio=true,Microphone=false,Mode="화면+소리",AudioCodec=container=="webm"?"Opus":"AAC",SampleRate=48000,WebcamSaveMode="Overlay",WebcamX=1,WebcamY=1};
    static async Task<object> Record(string root,string tools,string container,string timing,int percent)
    {
        string name=container+timing+percent;var s=Config(root,tools,name,container);s.AudioCompressionTiming=timing;s.TextOverlayEnabled=true;s.TextOverlayShowPreview=false;s.WebcamShowPreview=false;s.MouseShowEffects=false;
        s.TextOverlay=new("HDR",FontSize:18,Color:Color.White.ToArgb(),Outline:1,Shadow:1,X:0,Y:0);s.Cursor=true;s.Webcam=true;s.WebcamSize=s.WebcamHeightSize=percent;s.WebcamCropRegion=new(.25f,.25f,.5f,.5f);s.WebcamBlur=2;s.WebcamMosaic=4;s.MouseEffects=new(Highlight:true,HighlightSize:30,Left:new(Enabled:true,Shape:"Disc",Animation:"None"));s.Drawing.SetEnabled(true);s.Drawing.Commit(new(DrawingTool.Line,[new(.1f,.5f),new(.9f,.5f)],new(Color.Red.ToArgb(),6)));s.Drawing.CommitErase([new(.5f,.5f)],15,s.Area.Size);
        AudioCaptureSession? audio=null;using var session=new DirectRecordingSession(s,()=>new Source(s.Area.Size),(ss,p)=>audio=new AudioCaptureSession(ss,p,[WaveFormat.CreateIeeeFloatWaveFormat(48000,2)]),_=>new Camera(),validateHdrMonitor:false);session.HdrWhiteForTest=_=>80;int phase=0;byte[]? on=null;var off=new ConcurrentQueue<byte[]>();
        session.MouseFrame=()=>{long now=Stopwatch.GetTimestamp();return new(new Point(40,145),Cursors.Arrow.Handle,true,Volatile.Read(ref phase)==1?[]:[new(new Point(85,145),0,now)],now);};
        session.HdrComposedFrame=pixels=>{if(Volatile.Read(ref phase)==0)Volatile.Write(ref on,(byte[])pixels.Clone());else if(Volatile.Read(ref phase)==1)off.Enqueue((byte[])pixels.Clone());};
        var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();using var cancel=new CancellationTokenSource();var feed=Feed(audio!,cancel.Token);
        try
        {
            await Task.Delay(450);if(on is null||At(on,s.Area.Size,220,90)>1.1f||At(on,s.Area.Size,300,160)>1.1f)throw new IOException("Drawing/webcam not composited.");
            s.Drawing.Clear();session.SetWebcamInput(false);session.SetTextOverlay(false);session.SetCursorCapture(false);s.MouseEffects=new();Volatile.Write(ref phase,1);await Task.Delay(150);off.Clear();await Task.Delay(150);byte[] solid=HdrOverlayValidation.Solid(s.Area.Size);if(off.IsEmpty||off.Any(x=>!x.SequenceEqual(solid)))throw new IOException("Cleared or disabled overlay reappeared.");
            session.TogglePause();double pause=session.Elapsed.TotalSeconds;await Task.Delay(160);if(Math.Abs(session.Elapsed.TotalSeconds-pause)>.025)throw new IOException("Pause leaked into timeline.");session.TogglePause();await Task.Delay(100);double offTime=session.Elapsed.TotalSeconds-.1;
            Volatile.Write(ref phase,2);s.Drawing.Undo();session.SetWebcamInput(true);session.SetTextOverlay(true);session.SetCursorCapture(true);s.MouseEffects=new(Highlight:true,HighlightSize:30);await Task.Delay(350);session.Stop();cancel.Cancel();await feed;var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(60));if(!result.Item1)throw new IOException(result.Item2);
            string file=Directory.GetFiles(s.OutputFolder,"*."+container).Single();string json=await Run(tools,root,name+"-probe","ffprobe.exe",["-v","error","-select_streams","v:0","-show_streams","-of","json",file]);using var doc=JsonDocument.Parse(json);var stream=doc.RootElement.GetProperty("streams")[0];HdrVp9Validation.CheckMastering(stream);if(stream.GetProperty("pix_fmt").GetString()!="yuv420p10le"||stream.GetProperty("color_transfer").GetString()!="smpte2084")throw new IOException("HDR format lost during overlay encoding.");
            await Run(tools,root,name+"-decode","ffmpeg.exe",["-v","error","-xerror","-i",file,"-f","null","-"]);await Run(tools,root,name+"-seek","ffmpeg.exe",["-v","error","-ss","0.25","-i",file,"-frames:v","1","-f","null","-"]);
            string raw=Path.Combine(root,name+"-off.yuv");await Run(tools,root,name+"-off","ffmpeg.exe",["-v","error","-ss",offTime.ToString("F4",System.Globalization.CultureInfo.InvariantCulture),"-i",file,"-frames:v","1","-pix_fmt","yuv420p10le","-f","rawvideo",raw]);var actual=File.ReadAllBytes(raw);var reference=HdrRecordingOptions.Convert(solid,s.Area.Size,false);int offset=(90*320+220)*2;if(Math.Abs(BinaryPrimitives.ReadUInt16LittleEndian(actual.AsSpan(offset))-BinaryPrimitives.ReadUInt16LittleEndian(reference.AsSpan(offset)))>24)throw new IOException("Encoded disabled-overlay frame contains a ghost.");
            string sound=Path.Combine(root,name+".f32");await Run(tools,root,name+"-audio","ffmpeg.exe",["-v","error","-i",file,"-map","0:a:0","-ac","1","-ar","48000","-f","f32le",sound]);var samples=MemoryMarshal.Cast<byte,float>(File.ReadAllBytes(sound));double sum=0;foreach(float n in samples)sum+=n*n;double duration=samples.Length/48000.0;if(Math.Sqrt(sum/Math.Max(1,samples.Length))<.02||Math.Abs(duration-session.Elapsed.TotalSeconds)>.18)throw new IOException("Audio signal or timing mismatch.");
            return new{file,percent,timing,audioDuration=duration,elapsed=session.Elapsed.TotalSeconds,ghosts=false,previewsDisabledWhileRecordingOverlays=true};
        }
        finally{cancel.Cancel();await feed;}
    }
    static float At(byte[] data,Size size,int x,int y)=>(float)MemoryMarshal.Cast<byte,Half>(data.AsSpan())[(y*size.Width+x)*4];
    static Task<string> Run(string tools,string root,string name,string exe,IEnumerable<string> args)=>HdrAmdValidation.Run(tools,root,name,exe,args);
    static async Task Feed(AudioCaptureSession audio,CancellationToken cancellation){int n=0;while(!cancellation.IsCancellationRequested){float[] wave=new float[1920];for(int i=0;i<960;i++,n++)wave[i*2]=wave[i*2+1]=(float)(.1*Math.Sin(2*Math.PI*440*n/48000));audio.FeedForTest(0,MemoryMarshal.AsBytes(wave.AsSpan()).ToArray());await Task.Delay(20);}}
    sealed class Source(Size size):DirectRecordingSession.IFrameSource{readonly byte[] data=HdrOverlayValidation.Solid(size);public int Read(byte[] pixels){data.CopyTo(pixels,0);Thread.Sleep(3);return 1;}public void MoveTo(Point p){}public void Dispose(){}}
    sealed class Camera:IWebcamFrames{public int Width=>64;public int Height=>48;public int Fps=>30;public async Task Read(byte[] pixels,CancellationToken token){await Task.Delay(20,token);for(int y=0;y<Height;y++)for(int x=0;x<Width;x++){int i=(y*Width+x)*4;pixels[i]=(byte)(x*3);pixels[i+1]=(byte)(80+y*3);pixels[i+2]=50;pixels[i+3]=255;}}public void Dispose(){}}
}
