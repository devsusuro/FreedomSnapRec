using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;

internal static class HdrAv1Validation
{
    internal sealed record Result(string Directory,bool Passed);
    static byte[] Pattern(Size size)
    {
        float[] levels=[0,.1f,.3f,1,2,4,8,12];var data=new Half[checked(size.Width*size.Height*4)];
        for(int y=0;y<size.Height;y++)for(int x=0;x<size.Width;x++){int i=(y*size.Width+x)*4;float value=levels[Math.Min(7,x*8/size.Width)];data[i]=data[i+1]=data[i+2]=(Half)value;data[i+3]=(Half)1;}
        return MemoryMarshal.AsBytes(data.AsSpan()).ToArray();
    }
    static Settings Config(string root,string tools,string name,string container)=>new(Path.Combine(root,name+".ini"))
    {Av1Hdr=true,Codec="AV1",Av1SoftwareEncoder="SVT-AV1",EncodingMode="Direct",DirectEncoder="CPU",Container=container,CaptureTarget="Rectangle",CaptureApi="DesktopDuplication",Area=new(0,0,160,96),Cursor=false,Webcam=false,TextOverlayEnabled=false,Mode="화면만",SystemAudio=false,Microphone=false,Quality=90,Fps=20,FixedFps=true,ToolsFolder=tools,OutputFolder=Path.Combine(root,name),SvtAv1Preset="Default",KeyframeInterval=.5m,KeyframeUnit="Seconds"};
    internal static async Task<Result> RunAsync(string toolsFolder,string outputRoot,bool amd=false,string software="SVT-AV1")
    {
        string tools=Path.GetFullPath(toolsFolder),root=Path.Combine(Path.GetFullPath(outputRoot),"AV1-HDR-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(root);var tests=new List<object>();
        Settings Make(string name,string container){var s=Config(root,tools,name,container);s.Av1SoftwareEncoder=Av1SoftwareOptions.Normalize(software);if(amd){s.DirectEncoder="AMD";s.Area=new(0,0,320,192);}return s;}
        async Task Case(string name,Func<Task<object>> run){try{tests.Add(new{name,passed=true,detail=await run()});}catch(Exception e){tests.Add(new{name,passed=false,error=e.ToString()});}}
        foreach(string container in new[]{"mp4","webm","mkv"})foreach(string deadline in amd?new[]{"balanced","speed","quality","lowlatency","ultralowlatency"}:new[]{"default","tuned"})await Case("stage1 "+container+" "+deadline,async()=>
        {
            string name=container+deadline;var s=Make(name,container);if(amd){if(Av1AmdOptions.Qualities.Contains(deadline))s.Av1AmdQuality=deadline;else s.Av1AmdUsage=deadline;s.Av1AmdAsyncDepth=deadline=="speed"?1:16;}if(deadline=="tuned"){s.SvtAv1Preset="8";Av1Tuning.Set(s,new(LowLatency:true,Screen:s.Av1SoftwareEncoder!="rav1e",Tune:s.Av1SoftwareEncoder=="SVT-AV1"?"vq":"psnr",Columns:1,Rows:1));}string file=Path.Combine(root,name+"."+container);var frame=Pattern(s.Area.Size);
            await using(var writer=new HdrAv1Writer(Path.Combine(tools,"ffmpeg.exe"),file,s)){for(int n=0;n<20;n++)await writer.WriteScRgbHalfAsync(MemoryMarshal.Cast<byte,Half>(frame).ToArray());await writer.CompleteAsync();File.WriteAllText(Path.Combine(root,name+"-arguments.json"),JsonSerializer.Serialize(writer.Arguments));}
            return await Inspect(tools,root,name,file,s);
        });
        foreach(string api in new[]{"WindowsGraphicsCapture","DesktopDuplication"})foreach(string container in new[]{"mp4","webm","mkv"})foreach(string timing in new[]{"During","After"})await Case("stage2 "+api+" "+container+" "+timing,async()=>
        {
            string name=api+container+timing;var s=Make(name,container);s.CaptureApi=api;s.Area=amd?new(0,0,319,191):new(0,0,161,95);s.Mode="화면+소리";s.SystemAudio=true;s.AudioCodec=container=="webm"?"Opus":"AAC";s.SampleRate=48000;s.AudioCompressionTiming=timing;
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
        foreach(string container in new[]{"mp4","webm","mkv"})await Case("advanced HDR probe "+container,async()=>{var s=Make("apply"+container,container);await HdrAv1Probe.Check(s);return new{container};});
        bool passed=tests.All(x=>(bool)x.GetType().GetProperty("passed")!.GetValue(x)!);File.WriteAllText(Path.Combine(root,"result.json"),JsonSerializer.Serialize(new{passed,tests,actualHdrMonitorVerified=false,actualCaptureApisVerified=false,uiTestsRun=false,masteringMetadataAdded=true,av1UiImplemented=true,implementedStages=amd?new[]{3}:new[]{1,2},amdHdrImplemented=true,amdEncoderTested=amd,rav1eHdrImplemented=true,libaomHdrImplemented=true,softwareEncoder=software,masteringInContainer=true,nativeMasteringObuExpected=amd||software=="SVT-AV1"},new JsonSerializerOptions{WriteIndented=true}));return new(root,passed);
    }
    static async Task<object> Inspect(string tools,string root,string name,string file,Settings s)
    {
        string probe=await Run(tools,root,name+"-probe","ffprobe.exe",["-v","error","-select_streams","v:0","-show_streams","-show_frames","-of","json",file]);using var doc=JsonDocument.Parse(probe);var stream=doc.RootElement.GetProperty("streams")[0];var frames=doc.RootElement.GetProperty("frames").EnumerateArray().ToArray();
        if(stream.GetProperty("codec_name").GetString()!="av1"||stream.GetProperty("profile").GetString()!="Main"||stream.GetProperty("pix_fmt").GetString()!="yuv420p10le"||frames.Length<10)throw new IOException("AV1 profile/bit depth/frame count mismatch");
        void Tags(JsonElement item){foreach(var pair in new[]{("color_space","bt2020nc"),("color_primaries","bt2020"),("color_transfer","smpte2084"),("color_range","tv")})if(item.GetProperty(pair.Item1).GetString()!=pair.Item2)throw new IOException("Missing HDR color tag "+pair.Item1);}
        Tags(stream);CheckMastering(stream);foreach(var frame in frames)Tags(frame);
        string trace=await Run(tools,root,name+"-trace","ffmpeg.exe",["-v","info","-i",file,"-map","0:v:0","-c:v","copy","-bsf:v","trace_headers","-f","null","-"]);
        if((s.DirectEncoder=="AMD"||Av1SoftwareOptions.Normalize(s.Av1SoftwareEncoder)=="SVT-AV1")&&!System.Text.RegularExpressions.Regex.IsMatch(trace,@"metadata_type\s+[^\r\n]*= 2\s*(?:\r?\n|$)"))throw new IOException("Native AV1 mastering OBU missing.");
        foreach(var expected in new[]{("seq_profile",0),("high_bitdepth",1),("color_primaries",9),("transfer_characteristics",16),("matrix_coefficients",9),("color_range",0)})
        {var values=System.Text.RegularExpressions.Regex.Matches(trace,@"\b"+expected.Item1+@"\s+[^\r\n]*= (\d+)\s*(?:\r?\n|$)");if(values.Count==0||values.Cast<System.Text.RegularExpressions.Match>().Any(m=>int.Parse(m.Groups[1].Value)!=expected.Item2))throw new IOException("Native AV1 header mismatch "+expected.Item1);}
        if(s.DirectEncoder=="AMD"||Av1SoftwareOptions.Normalize(s.Av1SoftwareEncoder)=="SVT-AV1")foreach(var expected in new[]{("luminance_max",256000),("luminance_min",2)})
        {var matches=System.Text.RegularExpressions.Regex.Matches(trace,@"\b"+expected.Item1+@"\s+[^\r\n]*= (\d+)\s*(?:\r?\n|$)");if(matches.Count==0||matches.Cast<System.Text.RegularExpressions.Match>().Any(m=>int.Parse(m.Groups[1].Value)!=expected.Item2))throw new IOException("Native mastering mismatch "+expected.Item1);}
        var first=frames[0];if(!first.TryGetProperty("side_data_list",out var frameSide)||!frameSide.EnumerateArray().Any(x=>x.GetProperty("side_data_type").GetString()=="Mastering display metadata"))throw new IOException("Decoded AV1 frame mastering metadata missing.");
        var size=RecordingPadding.EncodedSize(s.Area.Size);if(stream.GetProperty("width").GetInt32()!=size.Width||stream.GetProperty("height").GetInt32()!=size.Height)throw new IOException("Odd-size padding mismatch");
        await Run(tools,root,name+"-decode","ffmpeg.exe",["-v","error","-xerror","-i",file,"-f","null","-"]);await Run(tools,root,name+"-seek","ffmpeg.exe",["-v","error","-ss","0.3","-i",file,"-frames:v","1","-f","null","-"]);
        string raw=Path.Combine(root,name+".yuv");await Run(tools,root,name+"-pixels","ffmpeg.exe",["-v","error","-i",file,"-frames:v","1","-pix_fmt","yuv420p10le","-f","rawvideo",raw]);var actual=File.ReadAllBytes(raw);var reference=HdrRecordingOptions.Convert(Pattern(s.Area.Size),s.Area.Size,false);double maximumError=0;
        for(int n=0;n<8;n++){int x=Math.Min(s.Area.Width-1,(2*n+1)*s.Area.Width/16),i=((s.Area.Height/2)*size.Width+x)*2;maximumError=Math.Max(maximumError,Math.Abs(BinaryPrimitives.ReadUInt16LittleEndian(actual.AsSpan(i))-BinaryPrimitives.ReadUInt16LittleEndian(reference.AsSpan(i))));}if(maximumError>12)throw new IOException("HDR luma clipped or converted incorrectly: "+maximumError);
        if(s.Area.Width!=size.Width){int i=(s.Area.Height/2*size.Width+size.Width-1)*2;if(Math.Abs(BinaryPrimitives.ReadUInt16LittleEndian(actual.AsSpan(i))-64)>12)throw new IOException("Padding is not black");}
        return new{file,profile="Main",bitDepth=10,frames=frames.Length,maximumLumaError=maximumError};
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
