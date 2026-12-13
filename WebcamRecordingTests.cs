using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class WebcamRecordingTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Pump(Task task,int seconds=60){var until=DateTime.UtcNow.AddSeconds(seconds);while(!task.IsCompleted&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}if(!task.IsCompleted)throw new TimeoutException("Test timed out");task.GetAwaiter().GetResult();}
    static async Task<JsonElement[]> Streams(string file)
    {
        var r=await RecordingRecovery.Run(ToolPaths.Ffprobe,["-v","error","-show_streams","-show_format","-of","json",file],CancellationToken.None);if(r.Code!=0)throw new Exception(r.Error);using var d=JsonDocument.Parse(r.Output);return d.RootElement.GetProperty("streams").EnumerateArray().Select(x=>x.Clone()).ToArray();
    }
    static async Task<double> Duration(string file)
    {
        var s=await Streams(file);return s.Single(x=>x.GetProperty("codec_type").GetString()=="video").GetProperty("duration").GetString() is {} value?double.Parse(value,System.Globalization.CultureInfo.InvariantCulture):throw new Exception("Missing duration");
    }
    static async Task Decode(string file)
    {
        var result=await RecordingSession.RunFfmpeg(["-v","error","-i",file,"-map","0:v:0","-f","null","-"],20);if(result.Code!=0)throw new Exception(result.Log);
    }
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);var results=new List<object>();
        void Check(string name,Action action){try{L.Load("ko-KR");action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"webcam-recording-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name)
        {
            string dir=Path.Combine(root,name);Directory.CreateDirectory(dir);return new Settings(Path.Combine(dir,"test.ini")){OutputFolder=dir,Mode="화면만",SystemAudio=false,Microphone=false,Webcam=true,WebcamSaveMode="Separate",Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location+new Size(20,20),new Size(160,120)),Fps=30,EncodingMode="Direct",DirectEncoder="CPU",Container="mp4",Codec="H264",KeyframeInterval=0,FixedFps=true,RecordingDateFormat="None",RecordingPrefix="pair",StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        }
        AudioCaptureSession Audio(Settings s,string p)=>new(s,p,Array.Empty<WaveFormat>());
        Check("Separate webcam component / shared timeline / pause excluded / MP4 video-only",()=>Pump(Task.Run(async()=>
        {
            var s=Config("component");using var webcam=WebcamRecording.Prepare(s,Path.Combine(s.OutputFolder,"master"),_=>new Camera())!;var clock=Stopwatch.StartNew();webcam.Begin(()=>clock.Elapsed);await Task.Delay(700);clock.Stop();webcam.SetPaused(true);await Task.Delay(500);webcam.SetPaused(false);clock.Start();await Task.Delay(700);clock.Stop();var result=await webcam.StopAsync();if(result.Error is not null)throw new Exception(result.Error);var streams=await Streams(result.Path!);if(streams.Length!=1||streams[0].GetProperty("codec_name").GetString()!="h264")throw new Exception("Webcam must contain H264 video only");double duration=await Duration(result.Path!);if(Math.Abs(duration-clock.Elapsed.TotalSeconds)>.13)throw new Exception("Pause clock mismatch "+duration+" / "+clock.Elapsed.TotalSeconds);await Decode(result.Path!);
        })));
        foreach(bool actual in new[]{false,true})Check((actual?"Real webcam":"Synthetic webcam")+" + Direct CPU screen / synchronized pause and finish / separate folder",()=>Pump(Task.Run(async()=>
        {
            var s=Config(actual?"actual-pair":"synthetic-pair");s.WebcamSeparateFolder=true;s.WebcamOutputFolder=Path.Combine(s.OutputFolder,"camera");s.WebcamBlur=2;s.WebcamMosaic=4;s.WebcamMosaicRegion=new RectangleF(.7f,.7f,.2f,.2f);
            if(actual){var formats=await WebcamCatalog.Formats(ToolPaths.For(s,"ffmpeg.exe"),(await WebcamCatalog.ReadDevices(ToolPaths.For(s,"ffmpeg.exe"),CancellationToken.None)).First(),CancellationToken.None);s.WebcamFormat=formats.First(f=>f.Width==640&&f.Encoding=="mjpeg").Id;}
            using var session=new DirectRecordingSession(s,()=>new ScreenFrames(),Audio,actual?null:_=>new Camera());var completion=new TaskCompletionSource<(bool Ok,string Text)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>completion.TrySetResult((ok,text));session.Start();await Task.Delay(700);session.TogglePause();await Task.Delay(500);session.TogglePause();await Task.Delay(700);session.Stop();var result=await completion.Task.WaitAsync(TimeSpan.FromSeconds(40));if(!result.Ok)throw new Exception(result.Text);
            string screen=Directory.GetFiles(s.OutputFolder,"*.mp4").Single(),camera=Directory.GetFiles(s.WebcamOutputFolder,"*.mp4").Single();double sd=await Duration(screen),cd=await Duration(camera);if(Math.Abs(sd-cd)>.15||sd>1.8||sd<1.2)throw new Exception("Pair durations "+sd+" / "+cd);if((await Streams(camera)).Any(x=>x.GetProperty("codec_type").GetString()=="audio"))throw new Exception("Unexpected camera audio");await Decode(screen);await Decode(camera);if(Directory.GetFiles(s.WebcamOutputFolder,"*.source.mkv").Length>0)throw new Exception("Completed source not cleaned");
            File.WriteAllText(Path.Combine(s.OutputFolder,"timing.json"),JsonSerializer.Serialize(new{screenSeconds=sd,webcamSeconds=cd,delta=Math.Abs(sd-cd)}));
        })));
        Check("Parallel preparation: screen clock runs while camera is pending",()=>Pump(Task.Run(async()=>
        {
            var s=Config("parallel-barrier");using var screenOpened=new ManualResetEventSlim();using var cameraOpened=new ManualResetEventSlim();using var releaseCamera=new ManualResetEventSlim();bool screenDisposed=false;
            using var session=new DirectRecordingSession(s,()=>{screenOpened.Set();if(!cameraOpened.Wait(3000))throw new Exception("Camera did not run concurrently");return new TrackedScreen(()=>screenDisposed=true);},Audio,_=>{cameraOpened.Set();if(!screenOpened.Wait(3000))throw new Exception("Screen did not run concurrently");if(!releaseCamera.Wait(3000))throw new Exception("Camera gate timed out");return new Camera();});
            var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,_)=>done.TrySetResult(ok);
            var starting=Task.Run(session.Start);if(!screenOpened.Wait(3000)||!cameraOpened.Wait(3000))throw new Exception("Missing concurrent preparation");await Task.Delay(200);
            await starting.WaitAsync(TimeSpan.FromSeconds(2));if(!session.Active||session.Frames==0||session.Elapsed==TimeSpan.Zero)throw new Exception("Screen waited for camera");releaseCamera.Set();await Task.Delay(500);session.Stop();if(!await done.Task.WaitAsync(TimeSpan.FromSeconds(30)))throw new Exception("Parallel recording failed");if(!screenDisposed)throw new Exception("Screen resource leaked");
        })));
        Check("Turning off a stalled webcam records a black frame without another device frame",()=>Pump(Task.Run(async()=>
        {
            var s=Config("stalled-off");
            using var webcam=WebcamRecording.Prepare(s,Path.Combine(s.OutputFolder,"master"),_=>new StalledCamera())!;
            var clock=Stopwatch.StartNew();webcam.Begin(()=>clock.Elapsed);
            await Task.Delay(320);webcam.SetEnabled(false,clock.Elapsed);
            await Task.Delay(450);clock.Stop();
            var result=await webcam.StopAsync();if(result.Error is not null||result.Path is null)throw new Exception(result.Error);
            string pixels=Path.Combine(s.OutputFolder,"brightness.raw");
            var decode=await RecordingRecovery.Run(ToolPaths.Ffmpeg,
                ["-v","error","-xerror","-n","-i",result.Path,"-vf","scale=1:1,format=gray","-fps_mode","passthrough",
                 "-enc_time_base:v","demux","-f","rawvideo",pixels],CancellationToken.None);
            byte[] brightness=File.ReadAllBytes(pixels);
            if(decode.Code!=0||brightness.Length<2||brightness[0]<100||brightness[^1]>16)
                throw new Exception("The last visible camera frame remained after OFF");
        })));
        Check("Screen initialization failure releases concurrently prepared camera",()=>Pump(Task.Run(async()=>
        {
            var s=Config("screen-init-failure");using var opened=new ManualResetEventSlim();using var disposed=new ManualResetEventSlim();
            using var session=new DirectRecordingSession(s,()=>{if(!opened.Wait(3000))throw new Exception("Camera not parallel");throw new IOException("screen init failed");},Audio,_=>{opened.Set();return new TrackedCamera(()=>disposed.Set());});
            try{session.Start();throw new Exception("Screen failure ignored");}catch(IOException e) when(e.Message=="screen init failed"){}
            if(!disposed.Wait(3000)||session.Active)throw new Exception("Prepared camera leaked");await Task.CompletedTask;
        })));
        Check("Preparation scope cleans late success and retains original failure",()=>
        {
            bool released=false;using(var prep=new RecordingPreparation<TrackedResource>(()=>{Thread.Sleep(30);return new TrackedResource(()=>released=true);})){}if(!released)throw new Exception("Late result leaked");
            using var failure=new RecordingPreparation<TrackedResource>(()=>throw new IOException("prepare failed"));try{failure.Take();throw new Exception("Missing error");}catch(IOException e) when(e.Message=="prepare failed"){}
        });
        Check("Preparation ownership transfers once / disabled does not open input",()=>
        {
            bool released=false;TrackedResource? owned;using(var prep=new RecordingPreparation<TrackedResource>(()=>new TrackedResource(()=>released=true))){owned=prep.Take();}if(released)throw new Exception("Transferred result disposed");owned!.Dispose();if(!released)throw new Exception("Owner could not dispose");using var disabled=new RecordingPreparation<TrackedResource>(()=>throw new Exception("Disabled input opened"),false);if(disabled.Take() is not null)throw new Exception("Disabled result");
        });
        Check("Windows automatic audio preparation overlaps camera / failure cleans camera",()=>Pump(Task.Run(async()=>
        {
            var s=Config("automatic-prepare-failure");s.EncodingMode="Automatic";using var opened=new ManualResetEventSlim();using var disposed=new ManualResetEventSlim();
            using var session=new RecordingSession(s,(settings,path)=>{if(!opened.Wait(3000))throw new Exception("Automatic camera not parallel");throw new IOException("audio init failed");},_=>{opened.Set();return new TrackedCamera(()=>disposed.Set());});
            try{session.Start();throw new Exception("Audio failure ignored");}catch(IOException e) when(e.Message=="audio init failed"){}
            if(!disposed.Wait(3000)||session.Active)throw new Exception("Automatic camera leaked");await Task.CompletedTask;
        })));
        Check("Camera disconnect warns; screen continues and playable outputs are preserved",()=>Pump(Task.Run(async()=>
        {
            var s=Config("disconnect");using var session=new DirectRecordingSession(s,()=>new ScreenFrames(),Audio,_=>new Camera(failAfter:30));var completion=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);var warning=new TaskCompletionSource();session.Message+=m=>{if(m.Contains("화면만"))warning.TrySetResult();};session.Completed+=(ok,text)=>completion.TrySetResult((ok,text));session.Start();await warning.Task.WaitAsync(TimeSpan.FromSeconds(10));if(!session.Active||completion.Task.IsCompleted)throw new Exception("Disconnect stopped screen");session.Stop();var result=await completion.Task.WaitAsync(TimeSpan.FromSeconds(15));if(!result.Item1||session.Active||session.Finalizing)throw new Exception("Screen failed");var files=Directory.GetFiles(s.OutputFolder,"*.mp4");if(files.Length!=2)throw new Exception("Playable outputs not preserved: "+result.Item2);foreach(var file in files)await Decode(file);
        })));
        Check("Startup camera failure keeps screen recording / overlay guard / cleanup",()=>Pump(Task.Run(async()=>
        {
            var s=Config("startup-failure");using(var session=new DirectRecordingSession(s,()=>new ScreenFrames(),Audio,_=>new Camera(failAfter:0))){var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,_)=>done.TrySetResult(ok);session.Start();await Task.Delay(200);if(!session.Active)throw new Exception("Camera failure stopped screen");session.Stop();if(!await done.Task.WaitAsync(TimeSpan.FromSeconds(20)))throw new Exception("Screen not saved");}
            s.WebcamSaveMode="Overlay";bool cameraOpened=false;try{using var invalid=WebcamRecording.Prepare(s,Path.Combine(s.OutputFolder,"overlay"),_=>{cameraOpened=true;return new Camera();});throw new Exception("Overlay should reject");}catch(InvalidOperationException){}if(cameraOpened)throw new Exception("Camera opened for unsupported mode");
        })));
        Check("Windows automatic pause delegation uses the same camera recorder",()=>Pump(Task.Run(async()=>
        {
            var s=Config("automatic-clock");s.EncodingMode="Automatic";using var session=new RecordingSession(s,Audio);using var camera=new LiveWebcamCompanion(s,Path.Combine(s.OutputFolder,"automatic"),_=>new Camera(),_=>{});var until=DateTime.UtcNow.AddSeconds(5);while(!camera.Ready&&DateTime.UtcNow<until)await Task.Delay(20);if(!camera.Ready)throw new Exception("Camera not ready");
            typeof(RecordingSession).GetField("webcam",Flags)!.SetValue(session,camera);typeof(RecordingSession).GetField("active",Flags)!.SetValue(session,true);var clock=(Stopwatch)typeof(RecordingSession).GetField("elapsed",Flags)!.GetValue(session)!;clock.Start();camera.Begin(()=>session.Elapsed);await Task.Delay(450);session.TogglePause();await Task.Delay(350);session.TogglePause();await Task.Delay(450);clock.Stop();var result=await camera.StopAsync();if(result.Error is not null)throw new Exception(result.Error);double duration=await Duration(result.Path!);if(Math.Abs(duration-clock.Elapsed.TotalSeconds)>.13)throw new Exception("Automatic clock mismatch");typeof(RecordingSession).GetField("active",Flags)!.SetValue(session,false);
        })));
        Check("Low webcam destination space triggers failure and preserves completed video",()=>Pump(Task.Run(async()=>
        {
            var s=Config("low-space");long available=1024L*1024*1024;
            string stem=OutputNames.Candidate(s.RecordingPrefix,s.RecordingDateFormat,3,DateTime.Now,1,false);
            using var camera=WebcamRecording.Prepare(s,Path.Combine(s.OutputFolder,stem),_=>new Camera(),_=>Volatile.Read(ref available))!;
            var failure=new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);camera.Failed+=e=>failure.TrySetResult(e);var clock=Stopwatch.StartNew();camera.Begin(()=>clock.Elapsed);await Task.Delay(600);Volatile.Write(ref available,0);await failure.Task.WaitAsync(TimeSpan.FromSeconds(3));clock.Stop();var result=await camera.StopAsync();if(result.Error is null||result.Path is null)throw new Exception("Low-space termination result");await Decode(result.Path);
        })));
        Check("Camera encoder failure stops recording without overwriting an output",()=>Pump(Task.Run(async()=>
        {
            var s=Config("encoder-error");using var camera=WebcamRecording.Prepare(s,Path.Combine(s.OutputFolder,"invalid"),_=>new Camera())!;
            var failure=new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);camera.Failed+=e=>failure.TrySetResult(e);var clock=Stopwatch.StartNew();camera.Begin(()=>clock.Elapsed);await Task.Delay(1200);((Process)typeof(WebcamRecording).GetField("encoder",Flags)!.GetValue(camera)!).Kill();await failure.Task.WaitAsync(TimeSpan.FromSeconds(8));clock.Stop();var result=await camera.StopAsync();if(result.Error is null)throw new Exception("Encoder error was ignored");
        })));
        Check("Collision reservation / existing files intact / INI effect and folder roundtrip",()=>
        {
            var s=Config("collision");string original=Path.Combine(s.OutputFolder,"same_webcam.mp4");File.WriteAllText(original,"keep");using var name=OutputNames.ReserveSibling(s.OutputFolder,"same_webcam",".mp4");if(name.Path==original||File.ReadAllText(original)!="keep")throw new Exception("Overwrite");
            s.WebcamSeparateFolder=true;s.WebcamOutputFolder=".\\camera\\";s.WebcamBlur=12;s.WebcamMosaic=20;s.WebcamX=.2f;s.WebcamY=.7f;s.WebcamBlurRegion=new(.1f,.2f,.3f,.4f);s.Save();var loaded=new Settings(s.ConfigPath);if(loaded.WebcamBlur!=12||loaded.WebcamMosaic!=20||loaded.WebcamBlurRegion!=s.WebcamBlurRegion||!loaded.WebcamSeparateFolder||loaded.WebcamX!=.2f)throw new Exception("INI mismatch");
        });
        Check("Blur and mosaic only alter selected webcam pixels / off is bit-exact",()=>
        {
            var data=new byte[80*60*4];for(int i=0;i<data.Length;i++)data[i]=(byte)(i*37+i/11);var original=data.ToArray();var region=new RectangleF(.25f,.25f,.5f,.5f);WebcamEffects.Apply(data,80,60,new(0,0,region,region));if(!data.SequenceEqual(original))throw new Exception("Off changed pixels");WebcamEffects.Apply(data,80,60,new(8,18,region,region));var pixels=WebcamEffects.Pixels(region,80,60);bool changed=false;for(int y=0;y<60;y++)for(int x=0;x<80;x++)for(int c=0;c<4;c++){int k=(y*80+x)*4+c;if(!pixels.Contains(x,y)&&data[k]!=original[k])throw new Exception("Effect leaked outside region");if(pixels.Contains(x,y)&&data[k]!=original[k])changed=true;}if(!changed)throw new Exception("No effect");
        });
        Check("Quick full-size restore / drag position / effect controls / cancel keeps settings",()=>
        {
            var s=Config("ui");s.Webcam=false;using var form=new EncoderSettingsForm(s);var positions=(List<WebcamPositionButton>)typeof(EncoderSettingsForm).GetField("webcamPositions",Flags)!.GetValue(form)!;form.WebcamScale.Value=35;positions[4].Checked=true;if(form.WebcamScale.Value!=100)throw new Exception("Full size");positions[0].Checked=true;if(form.WebcamScale.Value!=35)throw new Exception("Full size not restored");
            form.WebcamBlur.Value=8;form.WebcamMosaic.Value=12;form.WebcamFolderEnabled.Checked=true;form.WebcamSeparate.Checked=true;form.WebcamFolder.Text=Path.Combine(s.OutputFolder,"camera");var read=form.ReadWebcamOptions();if(read.Blur!=8||read.Mosaic!=12||!read.SeparateFolder||read.X!=0||read.Y!=0)throw new Exception("UI values");
            if(s.WebcamBlur!=0||s.WebcamSeparateFolder)throw new Exception("Unsaved settings changed");var bounds=WebcamCanvas.DragBounds(new Rectangle(0,0,400,300),new Size(640,480),50,.5f,.5f);if(bounds!=new Rectangle(100,75,200,150))throw new Exception("Relative geometry");
        });
    }
    sealed class TrackedResource(Action release):IDisposable{public void Dispose()=>release();}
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
    sealed class TrackedScreen(Action release):DirectRecordingSession.IFrameSource
    {
        public int Read(byte[] pixels){Array.Fill(pixels,(byte)100);return 1;}public void MoveTo(Point point){}public void Dispose()=>release();
    }
    sealed class TrackedCamera(Action release):IWebcamFrames
    {
        readonly Camera inner=new();public int Width=>inner.Width;public int Height=>inner.Height;public int Fps=>inner.Fps;
        public Task Read(byte[] pixels,CancellationToken token)=>inner.Read(pixels,token);public void Dispose(){inner.Dispose();release();}
    }
    sealed class ScreenFrames:DirectRecordingSession.IFrameSource
    {
        int frame;public int Read(byte[] pixels){Array.Fill(pixels,(byte)(frame++%200+20));for(int i=3;i<pixels.Length;i+=4)pixels[i]=255;return 1;}public void MoveTo(Point location){}public void Dispose(){}
    }
    sealed class Camera(int failAfter=int.MaxValue,int width=64,int height=48):IWebcamFrames
    {
        int frame;public int Width=>width;public int Height=>height;public int Fps=>30;
        public async Task Read(byte[] pixels,CancellationToken token){await Task.Delay(33,token).ConfigureAwait(false);if(frame++>=failAfter)throw new IOException("simulated webcam disconnect");for(int i=0;i<pixels.Length;i+=4){pixels[i]=(byte)(frame*7);pixels[i+1]=(byte)(i/4%255);pixels[i+2]=100;pixels[i+3]=255;}}
        public void Dispose(){}
    }
}
