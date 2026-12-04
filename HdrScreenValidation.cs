using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class HdrScreenValidation
{
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_test_copy(byte[] input,int tw,int th,int x,int y,int w,int h,int rotation,[Out]byte[] output,int length);
    internal sealed record Result(string Directory,bool Passed);
    internal static async Task<Result> RunAsync(string toolsFolder,string outputRoot)
    {
        string tools=Path.GetFullPath(toolsFolder),directory=Path.Combine(Path.GetFullPath(outputRoot),"HDR-SCREEN-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);System.IO.Directory.CreateDirectory(directory);
        var tests=new List<object>();var errors=new List<string>();
        void Test(string name,Action run){try{run();tests.Add(new{name,passed=true});}catch(Exception e){errors.Add(name+": "+e);tests.Add(new{name,passed=false,error=e.Message});}}
        Test("FP16 GPU crop/rotation preserves negative and >1 scRGB",()=>
        {
            const int tw=64,th=48;var values=new Half[tw*th*4];for(int y=0;y<th;y++)for(int x=0;x<tw;x++){int p=(y*tw+x)*4;values[p]=(Half)((x-8)/4f);values[p+1]=(Half)((y-4)/8f);values[p+2]=(Half)(x+y/2f);values[p+3]=(Half)1;}
            var input=MemoryMarshal.AsBytes(values.AsSpan()).ToArray();
            foreach(int rotation in new[]{1,2,3,4}){const int w=16,h=20,left=3,top=5;var dest=new byte[w*h*8];Marshal.ThrowExceptionForHR(rr_hdr_test_copy(input,tw,th,left,top,w,h,rotation,dest,dest.Length));var actual=MemoryMarshal.Cast<byte,Half>(dest.AsSpan());
                for(int y=0;y<h;y++)for(int x=0;x<w;x++){int sx=left+x,sy=top+y;(sx,sy)=rotation switch{2=>(top+y,th-1-left-x),3=>(tw-1-left-x,th-1-top-y),4=>(tw-1-top-y,left+x),_=>(sx,sy)};for(int c=0;c<4;c++)if(actual[(y*w+x)*4+c]!=values[(sy*tw+sx)*4+c])throw new IOException($"FP16 mismatch rotation {rotation} ({x},{y},{c})");}}
        });
        // Read each API on its own MTA thread. No forms, input simulation or HDR mode changes.
        foreach(string api in new[]{"WindowsGraphicsCapture","DesktopDuplication"})
        {
            var result=await Task.Run(()=>Capture(api,directory)).ConfigureAwait(false);tests.Add(result);
            if(!result.Passed)errors.Add(result.Error??api+" capture check failed");
        }
        foreach(string vendor in new[]{"CPU","AMD"})foreach(string container in new[]{"mp4","mkv"})
        {
            string name="session-"+vendor+"-"+container;
            try{tests.Add(await Session(tools,directory,name,vendor,container));}catch(Exception e){errors.Add(name+": "+e);tests.Add(new{name,passed=false,error=e.Message});}
        }
        File.WriteAllText(Path.Combine(directory,"result.json"),JsonSerializer.Serialize(new{passed=errors.Count==0,tests,errors,physicalHdrMonitorVerified=false,uiTestsRun=false,scope="FP16 GPU copy; actual SDR-desktop API behavior; synthetic HDR through production session, audio and pause"},new JsonSerializerOptions{WriteIndented=true}));return new(directory,errors.Count==0);
    }
    internal sealed record CaptureResult(string Api,bool Passed,bool FrameCaptured,int ColorSpace,int Format,bool SourceHdr,string? Note,string? Error);
    static CaptureResult Capture(string api,string directory)
    {
        var bounds=Screen.PrimaryScreen!.Bounds;var s=Config(directory,api,"CPU","mkv");s.CaptureApi=api;s.Area=new(bounds.Left+16,bounds.Top+16,64,48);s.Cursor=false;
        try
        {
            using var source=new HdrScreenSource(s,true);var data=new byte[64*48*8];var wait=Stopwatch.StartNew();int read=0;
            while(wait.Elapsed<TimeSpan.FromSeconds(4)){read=source.Read(data);if(read<0)Marshal.ThrowExceptionForHR(read);if(read==1)break;Thread.Sleep(5);}
            if(read!=1)throw new TimeoutException("No first frame.");var info=source.Info();if(info.Format!=10)throw new IOException("Capture did not return RGBA FP16.");
            var halves=MemoryMarshal.Cast<byte,Half>(data.AsSpan());foreach(Half h in halves)if(!Half.IsFinite(h))throw new IOException("Nonfinite capture sample.");
            _=HdrRecordingOptions.Convert(data,s.Area.Size,false);bool hdr=info.ColorSpace==12;
            if(!hdr){try{using var guarded=new HdrScreenSource(s);return new(api,false,true,info.ColorSpace,info.Format,false,null,"SDR production guard failed");}catch(IOException e)when(e.InnerException?.HResult==unchecked((int)0x80070032)){}}
            return new(api,true,true,info.ColorSpace,info.Format,hdr,hdr?"Actual HDR input; physical visual verification still required":"Actual FP16 capture on SDR; production HDR correctly rejected",null);
        }
        catch(Exception e)
        {
            // Desktop Duplication on an SDR desktop may return BGRA8. Never promote it and call it HDR.
            if(api=="DesktopDuplication"&&e is COMException{HResult:unchecked((int)0x80070032)})return new(api,true,false,0,0,false,"SDR desktop returned an unsupported non-FP16 surface; rejected as intended",null);
            string baseline;
            try{using var sdr=new DirectRecordingSession.NativeSource(s);baseline="Existing SDR source initialized successfully";}
            catch(Exception original){baseline="Existing SDR source also failed: "+original.Message;}
            return new(api,false,false,0,0,false,baseline,e.ToString());
        }
    }
    static Settings Config(string directory,string name,string vendor,string container)=>new(Path.Combine(directory,name+".ini")){Codec="HEVC",H265Hdr=true,H265SoftwareEncoder="x265",EncodingMode="Direct",DirectEncoder=vendor,Container=container,Mode="화면만",CaptureTarget="Rectangle",Area=new Rectangle(0,0,320,180),CaptureApi="WindowsGraphicsCapture",Cursor=false,SystemAudio=false,Microphone=false,Webcam=false,TextOverlayEnabled=false,FixedFps=true,Fps=20,Quality=70,OutputFolder=Path.Combine(directory,name),ToolsFolder=toolsPath};
    static string toolsPath="";
    sealed class Pattern(Size size):DirectRecordingSession.IFrameSource
    {
        int sequence;public int Read(byte[] pixels){var fixture=HdrX265Validation.Fixture(size,sequence++%12);var halves=Array.ConvertAll(fixture,x=>(Half)x);MemoryMarshal.AsBytes(halves.AsSpan()).CopyTo(pixels);Thread.Sleep(sequence%17==0?85:3);return 1;}public void MoveTo(Point p){}public void Dispose(){}
    }
    static async Task<object> Session(string tools,string directory,string name,string vendor,string container)
    {
        toolsPath=tools;var s=Config(directory,name,vendor,container);s.AudioCompressionTiming="During";s.Mode="화면+소리";s.SystemAudio=true;s.SampleRate=48000;AudioCaptureSession? captured=null;
        using var session=new DirectRecordingSession(s,()=>new Pattern(s.Area.Size),(ss,p)=>captured=new AudioCaptureSession(ss,p,[WaveFormat.CreateIeeeFloatWaveFormat(48000,2)]),validateHdrMonitor:false);
        var done=new TaskCompletionSource<(bool Ok,string Path)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,path)=>done.TrySetResult((ok,path));
        session.Start();using var ct=new CancellationTokenSource();var feed=Task.Run(async()=>{int n=0;while(!ct.IsCancellationRequested){var samples=new float[960*2];for(int i=0;i<960;i++,n++)samples[i*2]=samples[i*2+1]=(float)(.1*Math.Sin(2*Math.PI*440*n/48000));captured!.FeedForTest(0,MemoryMarshal.AsBytes(samples.AsSpan()).ToArray());await Task.Delay(20);}});
        await Task.Delay(350);session.TogglePause();double before=session.Elapsed.TotalSeconds;await Task.Delay(200);if(Math.Abs(session.Elapsed.TotalSeconds-before)>.03)throw new IOException("Pause leaked into elapsed time.");session.TogglePause();await Task.Delay(350);session.Stop();ct.Cancel();await feed;
        var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(45));if(!result.Ok)throw new IOException(result.Path);string file=System.IO.Directory.GetFiles(s.OutputFolder,"*."+container).Single();
        var observation=await HdrAmdValidation.InspectWithMetadata(tools,directory,name,file,HdrRecordingOptions.Metadata);
        using var firstFrame=JsonDocument.Parse(File.ReadAllText(Path.Combine(directory,name+"-first-frame.log")));
        var first=firstFrame.RootElement.GetProperty("frames")[0];
        bool unknownContentLightOmitted=!first.TryGetProperty("side_data_list",out var side)||!side.EnumerateArray().Any(x=>x.GetProperty("side_data_type").GetString()=="Content light level metadata");
        bool lightValid=observation.ContentLightMatches||HdrRecordingOptions.Metadata.MaxContentLightLevel==0&&HdrRecordingOptions.Metadata.MaxFrameAverageLightLevel==0&&unknownContentLightOmitted;
        if(!observation.Main10||!observation.FrameHdrTags||!observation.StreamHdrTags||!observation.MasteringWithinTolerance||!lightValid||observation.Width!=320||observation.Height!=180||observation.Frames<10)throw new IOException(JsonSerializer.Serialize(observation));
        await HdrAmdValidation.Run(tools,directory,name+"-decode","ffmpeg.exe",["-v","error","-i",file,"-f","null","-"]);
        await HdrAmdValidation.Run(tools,directory,name+"-seek","ffmpeg.exe",["-v","error","-ss","0.3","-i",file,"-frames:v","1","-f","null","-"]);
        string raw=Path.Combine(directory,name+"-audio.f32");await HdrAmdValidation.Run(tools,directory,name+"-audio","ffmpeg.exe",["-v","error","-i",file,"-map","0:a:0","-ac","1","-ar","48000","-f","f32le",raw]);
        var bytes=File.ReadAllBytes(raw);var samples=MemoryMarshal.Cast<byte,float>(bytes.AsSpan());double sum=0;foreach(float value in samples)sum+=value*value;double duration=samples.Length/48000.0,rms=Math.Sqrt(sum/Math.Max(1,samples.Length));
        if(Math.Abs(duration-session.Elapsed.TotalSeconds)>.15||rms<.02)throw new IOException($"Audio sync/tone check failed: {duration}s / {rms} RMS");
        return new{name,passed=true,file,observation,unknownContentLightOmitted,elapsed=session.Elapsed.TotalSeconds,audioDuration=duration,audioRms=rms};
    }
}
