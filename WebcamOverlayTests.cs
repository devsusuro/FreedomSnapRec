using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class WebcamOverlayTests
{
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);var results=new List<object>();
        async Task Check(string name,Func<Task> action){try{L.Load("ko-KR");await action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"webcam-overlay-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        void Pump(Task task){var until=DateTime.UtcNow.AddSeconds(120);while(!task.IsCompleted&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}if(!task.IsCompleted)throw new TimeoutException();task.GetAwaiter().GetResult();}
        Settings Config(string name)
        {
            var dir=Path.Combine(root,name);Directory.CreateDirectory(dir);return new Settings(Path.Combine(dir,"test.ini")){OutputFolder=dir,Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location,new Size(160,120)),Mode="화면만",Webcam=true,WebcamSaveMode="Overlay",WebcamSize=50,WebcamHeightSize=50,WebcamX=1,WebcamY=1,EncodingMode="Direct",DirectEncoder="CPU",Codec="H264",Container="mp4",Fps=30,FixedFps=true,KeyframeInterval=0,SystemAudio=false,Microphone=false,RecordingDateFormat="None",RecordingPrefix="composite",WebcamSeparateFolder=true,WebcamOutputFolder=@"Z:\not-existing-camera-folder"};
        }
        AudioCaptureSession Audio(Settings s,string prefix)=>new(s,prefix,s.SystemAudio?new[]{new WaveFormat(44100,16,2)}:Array.Empty<WaveFormat>());
        foreach(var (name,crop,size) in new[]{("crop",new RectangleF(.5f,0,.5f,1),50),("full",new RectangleF(0,0,1,1),50),("large",new RectangleF(.5f,0,.5f,1),150)})
        Pump(Check("Pixel composition / "+name+" / clipped geometry / opaque pixels",()=>Task.Run(async()=>
        {
            var s=Config(name);s.WebcamCropRegion=crop;s.WebcamSize=size;s.WebcamHeightSize=size;
            using var cam=WebcamOverlayRecording.Prepare(s,_=>new PatternCamera());var screen=Enumerable.Repeat((byte)10,160*120*4).ToArray();cam.Composite(screen);
            var bounds=WebcamOverlayRecording.Bounds(s,new Size(64,48));var visible=Rectangle.Intersect(new Rectangle(0,0,160,120),bounds);
            for(int y=0;y<120;y++)for(int x=0;x<160;x++)
            {
                int k=(y*160+x)*4;if(!visible.Contains(x,y)){if(screen[k]!=10||screen[k+1]!=10||screen[k+2]!=10)throw new Exception("Screen altered outside overlay");}
                else if(screen[k+3]!=255)throw new Exception("Nonopaque camera");
            }
            int cx=visible.Left+visible.Width/2,cy=visible.Top+visible.Height/2,center=(cy*160+cx)*4;
            if(name!="full"&&(screen[center+1]<180||screen[center+2]>30))throw new Exception("Crop pixels not used");
            var result=await cam.StopAsync();if(result.Error is not null||result.Path is not null||Directory.GetFiles(s.OutputFolder,"*webcam*").Length>0)throw new Exception("Unexpected separate output");
        })));
        Pump(Check("Effects processed before crop / mosaic region remains local",()=>Task.Run(async()=>
        {
            var s=Config("effects");s.Area=new Rectangle(s.Area.Location,new Size(64,48));s.WebcamSize=100;s.WebcamHeightSize=100;s.WebcamMosaic=30;s.WebcamMosaicRegion=new(0,0,.5f,1);
            using var cam=WebcamOverlayRecording.Prepare(s,_=>new PatternCamera(checker:true));var screen=new byte[64*48*4];cam.Composite(screen);
            int i=(20*64+20)*4,j=(20*64+21)*4;if(Math.Abs(screen[i]-screen[j])>2)throw new Exception("Mosaic not applied");
            i=(20*64+50)*4;j=(20*64+51)*4;if(Math.Abs(screen[i]-screen[j])<180)throw new Exception("Mosaic leaked beyond ROI");await cam.StopAsync();
        })));
        foreach(string mode in new[]{"lossless","utvideo","cpu","cpu-audio","hevc","av1","mpeg4","mf-software","mf-vfr","mf-request-hw","real-camera"})Pump(Check("Record, pause, finalize and decode composite / "+mode,()=>Task.Run(async()=>
        {
            var s=Config(mode);if(mode=="lossless"){s.Codec="FFV1";s.Container="mkv";s.FixedFps=false;}if(mode=="utvideo"){s.Codec="UtVideo";s.Container="mkv";}if(mode=="hevc")s.Codec="HEVC";if(mode=="av1")s.Codec="AV1";if(mode=="mpeg4")s.Codec="MPEG4";if(mode=="cpu-audio"){s.SystemAudio=true;s.Mode="화면+소리";}if(mode.StartsWith("mf")){s.EncodingMode="Automatic";s.Hardware=mode=="mf-request-hw";if(mode=="mf-vfr")s.FixedFps=false;}
            Func<Settings,IWebcamFrames>? factory=mode=="real-camera"?null:_=>new PatternCamera(animated:true);
            using IRecordingSession session=s.EncodingMode=="Automatic"?new RecordingSession(s,Audio,factory,()=>new StaticScreen()):new DirectRecordingSession(s,()=>new StaticScreen(),Audio,factory);
            var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));var start=Stopwatch.StartNew();session.Start();double startup=start.Elapsed.TotalMilliseconds;
            var rawSession=session as DirectRecordingSession??(DirectRecordingSession)typeof(RecordingSession).GetField("overlaySession",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(session)!;
            var companion=(LiveWebcamCompanion)typeof(DirectRecordingSession).GetField("webcam",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(rawSession)!;
            var until=DateTime.UtcNow.AddSeconds(12);while(!companion.Ready&&DateTime.UtcNow<until)await Task.Delay(20);if(!companion.Ready)throw new Exception("Camera did not become ready");double sample=session.Elapsed.TotalSeconds+.15;
            await Task.Delay(650);session.TogglePause();await Task.Delay(350);session.TogglePause();await Task.Delay(650);session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(40));if(!result.Item1)throw new Exception(result.Item2);
            string file=Directory.GetFiles(s.OutputFolder,"*."+s.Container).Single();var decode=await RecordingSession.RunFfmpeg(["-v","error","-i",file,"-f","null","-"],20);if(decode.Code!=0)throw new Exception(decode.Log);
            var probe=await RecordingRecovery.Run(ToolPaths.Ffprobe,["-v","error","-show_streams","-show_format","-of","json",file],CancellationToken.None);if(probe.Code!=0)throw new Exception(probe.Error);
            using var doc=JsonDocument.Parse(probe.Output);var streams=doc.RootElement.GetProperty("streams").EnumerateArray().ToArray();if(streams.Length!=(s.SystemAudio?2:1)||streams[0].GetProperty("width").GetInt32()!=160||streams[0].GetProperty("height").GetInt32()!=120)throw new Exception("Unexpected stream");
            double duration=double.Parse(doc.RootElement.GetProperty("format").GetProperty("duration").GetString()!,System.Globalization.CultureInfo.InvariantCulture);if(duration<1.1||Math.Abs(duration-session.Elapsed.TotalSeconds)>.2)throw new Exception("Pause duration "+duration);
            string first=Path.Combine(s.OutputFolder,"first.bgra");var pixels=await RecordingSession.RunFfmpeg(["-v","error","-i",file,"-ss",sample.ToString("0.000",System.Globalization.CultureInfo.InvariantCulture),"-frames:v","1","-pix_fmt","bgra","-f","rawvideo",first],20);if(pixels.Code!=0)throw new Exception(pixels.Log);
            var bytes=File.ReadAllBytes(first);int outside=(10*160+10)*4,inside=(100*160+140)*4;
            if(mode!="real-camera"&&bytes[inside+1]<160)throw new Exception("Webcam absent from encoded output");if(Math.Abs(bytes[outside]-10)>6||Math.Abs(bytes[outside+1]-10)>6||Math.Abs(bytes[outside+2]-10)>6)throw new Exception("Desktop outside overlay changed");
            if(Directory.GetFiles(s.OutputFolder,"*webcam*").Length>0)throw new Exception("Overlay wrote separate camera file");
            if(mode=="utvideo"){s.Codec="UtVideo";s.Container="mkv";}if(mode=="hevc")s.Codec="HEVC";if(mode=="av1")s.Codec="AV1";if(mode=="mpeg4")s.Codec="MPEG4";if(mode=="cpu-audio"){s.SystemAudio=true;s.Mode="화면+소리";}if(mode.StartsWith("mf")){var raw=(DirectRecordingSession)typeof(RecordingSession).GetField("overlaySession",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(session)!;if(raw.EncoderName!="Windows Media Foundation")throw new Exception("Automatic selection not retained");}
            File.WriteAllText(Path.Combine(s.OutputFolder,"timing.json"),JsonSerializer.Serialize(new{startupMs=startup,duration,frames=session.Frames,actualCamera=mode=="real-camera",screenSource="synthetic"}));
        })));
        Pump(Check("Overlay disconnect warns and screen recording continues",()=>Task.Run(async()=>
        {
            var s=Config("disconnect");using var session=new DirectRecordingSession(s,()=>new StaticScreen(),Audio,_=>new PatternCamera(failAfter:25));var done=new TaskCompletionSource<(bool,string)>();var warning=new TaskCompletionSource();session.Message+=m=>{if(m.Contains("화면만"))warning.TrySetResult();};session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();await warning.Task.WaitAsync(TimeSpan.FromSeconds(10));if(!session.Active||done.Task.IsCompleted)throw new Exception("Camera failure stopped screen");session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(15));if(!result.Item1||session.Active||session.Finalizing)throw new Exception("Screen not saved");
        })));
        Pump(Check("Stalled overlay reports failure during an unchanged VFR recording",()=>Task.Run(async()=>
        {
            var s=Config("stall");s.FixedFps=false;
            using var session=new DirectRecordingSession(s,()=>new StaticScreen(),Audio,_=>new StalledCamera());
            var warning=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var done=new TaskCompletionSource<(bool Ok,string Path)>(TaskCreationOptions.RunContinuationsAsynchronously);
            session.Message+=m=>{if(m.Contains(L.T("webcam.disconnected")))warning.TrySetResult();};
            session.Completed+=(ok,path)=>done.TrySetResult((ok,path));
            session.Start();await warning.Task.WaitAsync(TimeSpan.FromSeconds(8));
            if(!session.Active)throw new Exception("Webcam failure stopped the screen recording");
            await Task.Delay(250);session.Stop();
            var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(15));
            if(!result.Ok||session.Frames<2)throw new Exception("No replacement screen frame after webcam stopped");
        })));
        Pump(Check("Screen startup failure releases overlay camera",()=>Task.Run(()=>
        {
            var s=Config("start-fail");using var closed=new ManualResetEventSlim();using var session=new DirectRecordingSession(s,()=>throw new IOException("screen failed"),Audio,_=>new PatternCamera(onDispose:()=>closed.Set()));try{session.Start();throw new Exception("Failure ignored");}catch(IOException e) when(e.Message=="screen failed"){}if(!closed.Wait(3000))throw new Exception("Camera leaked");
        })));
        Pump(Check("Pending UI: no explanatory row / nearby HW help",()=>
        {
            using var main=new MainForm(Config("ui"),preview:true);main.Show();Application.DoEvents();var f=BindingFlags.Instance|BindingFlags.NonPublic;
            var summary=(Label)typeof(MainForm).GetField("encoderSummary",f)!.GetValue(main)!;if(summary.Parent is not null)throw new Exception("Explanatory row still present");var inputs=(Dictionary<string,Control>)typeof(MainForm).GetField("inputs",f)!.GetValue(main)!;var hw=inputs["Hardware"];var help=(Button)typeof(MainForm).GetField("hardwareHelp",f)!.GetValue(main)!;if(help.Parent!=hw.Parent||help.Left<hw.Right||help.Left-hw.Right>12)throw new Exception("HW help too far away");main.Close();return Task.CompletedTask;
        }));
    }
    sealed class StaticScreen:DirectRecordingSession.IFrameSource
    {
        int reads;public int Read(byte[] pixels){if(reads++>0)return 0;Array.Fill(pixels,(byte)10);for(int i=3;i<pixels.Length;i+=4)pixels[i]=255;return 1;}public void MoveTo(Point p){}public void Dispose(){}
    }
    sealed class StalledCamera:IWebcamFrames
    {
        int frames;
        public int Width=>64;public int Height=>48;public int Fps=>30;
        public async Task Read(byte[] pixels,CancellationToken token)
        {
            if(frames++>0)await Task.Delay(Timeout.Infinite,token);
            Array.Fill(pixels,(byte)190);
        }
        public void Dispose(){}
    }
    sealed class PatternCamera(bool checker=false,bool animated=false,int failAfter=int.MaxValue,Action? onDispose=null):IWebcamFrames
    {
        int frame,disposed;public int Width=>64;public int Height=>48;public int Fps=>30;
        public async Task Read(byte[] pixels,CancellationToken token)
        {
            await Task.Delay(33,token).ConfigureAwait(false);if(frame++>=failAfter)throw new IOException("simulated disconnect");
            for(int y=0;y<48;y++)for(int x=0;x<64;x++){int i=(y*64+x)*4;pixels[i]=checker?(byte)(x%2==0?0:240):(byte)5;pixels[i+1]=x>=32?(byte)(animated?180+frame%60:220):(byte)15;pixels[i+2]=x<32?(byte)220:(byte)10;pixels[i+3]=0;}
        }
        public void Dispose(){if(Interlocked.Exchange(ref disposed,1)==0)onDispose?.Invoke();}
    }
}
