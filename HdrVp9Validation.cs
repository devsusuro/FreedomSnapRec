using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;

internal static class HdrVp9Validation
{
    internal sealed record Result(string Directory,bool Passed);
    static byte[] Pattern(Size size)
    {
        float[] levels=[0,.1f,.3f,1,2,4,8,12];var data=new Half[checked(size.Width*size.Height*4)];
        for(int y=0;y<size.Height;y++)for(int x=0;x<size.Width;x++){int i=(y*size.Width+x)*4;float value=levels[Math.Min(7,x*8/size.Width)];data[i]=data[i+1]=data[i+2]=(Half)value;data[i+3]=(Half)1;}
        return MemoryMarshal.AsBytes(data.AsSpan()).ToArray();
    }
    static Settings Config(string root,string tools,string name,string container)=>new(Path.Combine(root,name+".ini"))
    {Vp9Hdr=true,Codec="VP9",EncodingMode="Direct",DirectEncoder="CPU",Container=container,CaptureTarget="Rectangle",CaptureApi="DesktopDuplication",Area=new(0,0,160,96),Cursor=false,Webcam=false,TextOverlayEnabled=false,Mode="화면만",SystemAudio=false,Microphone=false,Quality=90,Fps=20,FixedFps=true,ToolsFolder=tools,OutputFolder=Path.Combine(root,name),Vp9Deadline="realtime",Vp9Speed=6,KeyframeInterval=.5m,KeyframeUnit="Seconds"};
    internal static async Task<Result> RunAsync(string toolsFolder,string outputRoot)
    {
        string tools=Path.GetFullPath(toolsFolder),root=Path.Combine(Path.GetFullPath(outputRoot),"VP9-HDR-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(root);var tests=new List<object>();
        async Task Case(string name,Func<Task<object>> run){try{tests.Add(new{name,passed=true,detail=await run()});}catch(Exception e){tests.Add(new{name,passed=false,error=e.ToString()});}}
        foreach(string container in new[]{"mp4","webm","mkv"})foreach(string deadline in new[]{"realtime","good"})await Case("stage1 "+container+" "+deadline,async()=>
        {
            string name=container+deadline;var s=Config(root,tools,name,container);s.Vp9Deadline=deadline;s.Vp9Speed=deadline=="good"?3:6;s.Vp9Lookahead=deadline=="good"?4:0;string file=Path.Combine(root,name+"."+container);var frame=Pattern(s.Area.Size);
            await using(var writer=new HdrVp9Writer(Path.Combine(tools,"ffmpeg.exe"),file,s)){for(int n=0;n<20;n++)await writer.WriteScRgbHalfAsync(MemoryMarshal.Cast<byte,Half>(frame).ToArray());await writer.CompleteAsync();File.WriteAllText(Path.Combine(root,name+"-arguments.json"),JsonSerializer.Serialize(writer.Arguments));}
            return await Inspect(tools,root,name,file,s);
        });
        foreach(string api in new[]{"WindowsGraphicsCapture","DesktopDuplication"})foreach(string container in new[]{"mp4","webm","mkv"})foreach(string timing in new[]{"During","After"})await Case("stage2 "+api+" "+container+" "+timing,async()=>
        {
            string name=api+container+timing;var s=Config(root,tools,name,container);s.CaptureApi=api;s.Area=new(0,0,161,95);s.Mode="화면+소리";s.SystemAudio=true;s.AudioCodec=container=="webm"?"Opus":"AAC";s.SampleRate=48000;s.AudioCompressionTiming=timing;
            AudioCaptureSession? audio=null;using var session=new DirectRecordingSession(s,()=>new Source(s.Area.Size),(ss,p)=>audio=new AudioCaptureSession(ss,p,[WaveFormat.CreateIeeeFloatWaveFormat(48000,2)]),validateHdrMonitor:false);
            session.HdrWhiteForTest=_=>80;var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();using var cancel=new CancellationTokenSource();var feed=Feed(audio!,cancel.Token);
            try
            {
                await Task.Delay(400);session.TogglePause();double paused=session.Elapsed.TotalSeconds;await Task.Delay(160);if(Math.Abs(session.Elapsed.TotalSeconds-paused)>.025)throw new IOException("Pause time leaked");session.TogglePause();await Task.Delay(450);session.Stop();cancel.Cancel();await feed;
                var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(60));if(!result.Item1)throw new IOException(result.Item2);string file=Directory.GetFiles(s.OutputFolder,"*."+container).Single();var detail=await Inspect(tools,root,name,file,s);
                string raw=Path.Combine(root,name+".f32");await Run(tools,root,name+"-audio","ffmpeg.exe",["-v","error","-i",file,"-map","0:a:0","-ac","1","-ar","48000","-f","f32le",raw]);var samples=MemoryMarshal.Cast<byte,float>(File.ReadAllBytes(raw));double sum=0;foreach(var sample in samples)sum+=sample*sample;double duration=samples.Length/48000.0;if(Math.Sqrt(sum/Math.Max(1,samples.Length))<.02||Math.Abs(duration-session.Elapsed.TotalSeconds)>.18)throw new IOException("Audio signal/timing mismatch");
                File.WriteAllText(Path.Combine(root,name+"-finalization.log"),session.FinalizationLog);return new{detail,audioDuration=duration,elapsed=session.Elapsed.TotalSeconds,syntheticInput=true,captureApiActuallyInvoked=false};
            }
            finally{cancel.Cancel();await feed;}
        });
        bool passed=tests.All(x=>(bool)x.GetType().GetProperty("passed")!.GetValue(x)!);File.WriteAllText(Path.Combine(root,"result.json"),JsonSerializer.Serialize(new{passed,tests,actualHdrMonitorVerified=false,actualCaptureApisVerified=false,uiTestsRun=false,masteringMetadataAdded=true,stage3UiImplemented=true},new JsonSerializerOptions{WriteIndented=true}));return new(root,passed);
    }
    static async Task<object> Inspect(string tools,string root,string name,string file,Settings s)
    {
        string probe=await Run(tools,root,name+"-probe","ffprobe.exe",["-v","error","-select_streams","v:0","-show_streams","-show_frames","-of","json",file]);using var doc=JsonDocument.Parse(probe);var stream=doc.RootElement.GetProperty("streams")[0];var frames=doc.RootElement.GetProperty("frames").EnumerateArray().ToArray();
        if(stream.GetProperty("codec_name").GetString()!="vp9"||stream.GetProperty("profile").GetString()!="Profile 2"||stream.GetProperty("pix_fmt").GetString()!="yuv420p10le"||frames.Length<10)throw new IOException("VP9 profile/bit depth/frame count mismatch");
        void Tags(JsonElement item){foreach(var pair in new[]{("color_space","bt2020nc"),("color_primaries","bt2020"),("color_transfer","smpte2084"),("color_range","tv")})if(item.GetProperty(pair.Item1).GetString()!=pair.Item2)throw new IOException("Missing HDR color tag "+pair.Item1);}
        Tags(stream);CheckMastering(stream);foreach(var frame in frames)Tags(frame);
        var size=RecordingPadding.EncodedSize(s.Area.Size);if(stream.GetProperty("width").GetInt32()!=size.Width||stream.GetProperty("height").GetInt32()!=size.Height)throw new IOException("Odd-size padding mismatch");
        await Run(tools,root,name+"-decode","ffmpeg.exe",["-v","error","-xerror","-i",file,"-f","null","-"]);await Run(tools,root,name+"-seek","ffmpeg.exe",["-v","error","-ss","0.3","-i",file,"-frames:v","1","-f","null","-"]);
        string raw=Path.Combine(root,name+".yuv");await Run(tools,root,name+"-pixels","ffmpeg.exe",["-v","error","-i",file,"-frames:v","1","-pix_fmt","yuv420p10le","-f","rawvideo",raw]);var actual=File.ReadAllBytes(raw);var reference=HdrRecordingOptions.Convert(Pattern(s.Area.Size),s.Area.Size,false);double maximumError=0;
        for(int n=0;n<8;n++){int x=Math.Min(s.Area.Width-1,(2*n+1)*s.Area.Width/16),i=((s.Area.Height/2)*size.Width+x)*2;maximumError=Math.Max(maximumError,Math.Abs(BinaryPrimitives.ReadUInt16LittleEndian(actual.AsSpan(i))-BinaryPrimitives.ReadUInt16LittleEndian(reference.AsSpan(i))));}if(maximumError>12)throw new IOException("HDR luma clipped or converted incorrectly: "+maximumError);
        if(s.Area.Width!=size.Width){int i=(s.Area.Height/2*size.Width+size.Width-1)*2;if(Math.Abs(BinaryPrimitives.ReadUInt16LittleEndian(actual.AsSpan(i))-64)>12)throw new IOException("Padding is not black");}
        return new{file,profile="Profile 2",bitDepth=10,frames=frames.Length,maximumLumaError=maximumError};
    }
    static Task<string> Run(string tools,string root,string name,string exe,IEnumerable<string> args)=>HdrAmdValidation.Run(tools,root,name,exe,args);
    internal static void CheckMastering(JsonElement stream)
    {
        if(!stream.TryGetProperty("side_data_list",out var side))throw new IOException("Missing mastering metadata.");
        var data=side.EnumerateArray().Single(x=>x.GetProperty("side_data_type").GetString()=="Mastering display metadata");
        foreach(var pair in new[]{("red_x",.708),("red_y",.292),("green_x",.170),("green_y",.797),("blue_x",.131),("blue_y",.046),("white_point_x",.3127),("white_point_y",.329),("max_luminance",1000.0),("min_luminance",.0001)})
        {var parts=data.GetProperty(pair.Item1).GetString()!.Split('/');double actual=double.Parse(parts[0],System.Globalization.CultureInfo.InvariantCulture)/(parts.Length>1?double.Parse(parts[1],System.Globalization.CultureInfo.InvariantCulture):1);if(Math.Abs(actual-pair.Item2)>.000001)throw new IOException("Wrong mastering value "+pair.Item1);}
        if(side.EnumerateArray().Any(x=>x.GetProperty("side_data_type").GetString()=="Content light level metadata"))throw new IOException("Unknown CLL/FALL should be omitted.");
    }
    static async Task Feed(AudioCaptureSession audio,CancellationToken cancellation){int n=0;while(!cancellation.IsCancellationRequested){float[] wave=new float[1920];for(int i=0;i<960;i++,n++)wave[i*2]=wave[i*2+1]=(float)(.1*Math.Sin(2*Math.PI*440*n/48000));audio.FeedForTest(0,MemoryMarshal.AsBytes(wave.AsSpan()).ToArray());await Task.Delay(20);}}
    sealed class Source(Size size):DirectRecordingSession.IFrameSource{readonly byte[] data=Pattern(size);public int Read(byte[] pixels){data.CopyTo(pixels,0);Thread.Sleep(3);return 1;}public void MoveTo(Point p){}public void Dispose(){}}
}
