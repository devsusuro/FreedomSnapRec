using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class EncoderPreflightTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    sealed class Frames : DirectRecordingSession.IFrameSource
    {
        public int Read(byte[] pixels){for(int i=0;i<pixels.Length;i+=4){pixels[i]=40;pixels[i+1]=90;pixels[i+2]=160;pixels[i+3]=255;}return 1;}
        public void MoveTo(Point point){}public void Dispose(){}
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"encoder-preflight-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){EncodingMode="Direct",DirectEncoder="CPU",Mode="화면만",Area=new Rectangle(40,60,320,240),StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        Check("GPU inventory distinguishes replacement, removal and order from timing or a failed query",()=>
        {
            var a=new GpuInventory.Adapter("A",0x1002,Luid:11);
            var b=new GpuInventory.Adapter("B",0x10DE,Luid:22,Index:1);
            var prior=new GpuInventory.Result([a,b],1,null);
            bool Changed(params GpuInventory.Adapter[] devices)=>GpuInventory.Changed(prior,new(devices,2,null));
            if(Changed(a,b)||!Changed(b,a)||!Changed(a with{Luid=12},b)||!Changed()||
                GpuInventory.Changed(prior,new([],1,"failed"))||
                !GpuInventory.Changed(prior with{Error="failed"},prior))
                throw new InvalidOperationException("GPU inventory change detection");
        });
        Check("Concurrent warmup and recording share one immutable probe; no repeated completed check",()=>
        {
            int normal=0;var entered=new TaskCompletionSource();var release=new TaskCompletionSource();var settings=Config("shared");int received=0;int startingQuality=settings.Quality;
            var cache=new EncoderPreflight(async s=>{received=s.Quality;Interlocked.Increment(ref normal);entered.SetResult();await release.Task.ConfigureAwait(false);});
            var warm=cache.Get(settings);entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            var resolved=cache.Resolve(settings);if(resolved.IsCompleted)throw new Exception("Did not wait for in-flight check");
            if(!ReferenceEquals(warm,cache.Get(settings)))throw new Exception("Duplicate job");settings.Quality=12;release.SetResult();resolved.GetAwaiter().GetResult();
            var original=Config("original");cache.Resolve(original).GetAwaiter().GetResult();if(normal!=1||received!=startingQuality)throw new Exception("Snapshot/cache counts");
        });
        Check("Background errors are data; REC reports error and a subsequent request retries",()=>
        {
            int checks=0;var settings=Config("error");var cache=new EncoderPreflight(s=>++checks==1?Task.FromException(new IOException("Unavailable encoder")):Task.CompletedTask);
            if(cache.Get(settings).GetAwaiter().GetResult().Error is not IOException)throw new Exception("Background failure lost");
            try{cache.Resolve(settings).GetAwaiter().GetResult();throw new Exception("Failure swallowed");}catch(IOException e) when(e.Message=="Unavailable encoder"){}
            cache.Resolve(settings).GetAwaiter().GetResult();if(checks!=2)throw new Exception("Failure not retried");
        });
        Check("Identity covers encoder options and dimensions, ignores movement and audio",()=>
        {
            var settings=Config("identity");string key=EncoderPreflight.Identity(settings);
            foreach(Action<Settings> change in new Action<Settings>[] {s=>s.DirectEncoder="AMD",s=>s.Codec="HEVC",s=>s.Area=new Rectangle(0,0,640,480),s=>s.Fps=90,s=>s.Quality=40,s=>s.QpMode="Range",s=>s.Container="avi",s=>s.KeyframeInterval=1})
            {var copy=settings.Snapshot();change(copy);if(EncoderPreflight.Identity(copy)==key)throw new Exception("Missing invalidation");}
            settings.Area=new Rectangle(700,400,320,240);settings.Microphone=true;settings.OutputFolder="elsewhere";settings.OutputDevice="changed";settings.SampleRate=48000;
            if(EncoderPreflight.Identity(settings)!=key)throw new Exception("Unnecessary audio/location probe");
            settings.KeyframeInterval=2;key=EncoderPreflight.Identity(settings);settings.KeyframeUnit="Frames";if(key==EncoderPreflight.Identity(settings))throw new Exception("Keyframe unit");
        });
        Check("Changed FFmpeg timestamp invalidates successful results",()=>
        {
            var settings=Config("tool");settings.ToolsFolder=Path.Combine(directory,"tool-fixture");Directory.CreateDirectory(settings.ToolsFolder);var file=new FileInfo(Path.Combine(settings.ToolsFolder,"ffmpeg.exe"));File.WriteAllText(file.FullName,"fixture");var stamp=file.LastWriteTimeUtc;string key=EncoderPreflight.Identity(settings);
            try{file.LastWriteTimeUtc=stamp.AddSeconds(-10);if(key==EncoderPreflight.Identity(settings))throw new Exception("Tool not invalidated");}finally{file.LastWriteTimeUtc=stamp;}
        });
        Check("Idle polling tracks edits while REC detects changes behind an unchanged tools path",()=>
        {
            var s=Config("idle-tool");s.ToolsFolder=Directory.CreateDirectory(Path.Combine(directory,"idle-tools")).FullName;
            var exe=Path.Combine(s.ToolsFolder,"ffmpeg.exe");
            var dll=Path.Combine(s.ToolsFolder,"avcodec-99.dll");
            File.WriteAllText(exe,"one");File.WriteAllText(dll,"one");
            string idle=EncoderPreflight.PollKey(s);
            int probes=0;
            var cache=new EncoderPreflight(_=>{probes++;return Task.CompletedTask;});
            void Resolve(int expected)
            {
                if(EncoderPreflight.PollKey(s)!=idle)throw new Exception("File change affected edit detection");
                cache.Resolve(s).GetAwaiter().GetResult();
                if(probes!=expected)throw new Exception("Unexpected probe count "+probes);
            }
            Resolve(1);Resolve(1);
            File.AppendAllText(dll,"two");Resolve(2);
            File.SetLastWriteTimeUtc(exe,File.GetLastWriteTimeUtc(exe).AddSeconds(-10));Resolve(3);
            var changed=s.Snapshot();changed.ToolsFolder=Path.Combine(directory,"second-tools");
            if(EncoderPreflight.PollKey(changed)==idle)throw new Exception("Folder edit missed");
            changed=s.Snapshot();changed.Fps++;
            if(EncoderPreflight.PollKey(changed)==idle)throw new Exception("FPS edit missed");
        });
        Check("Vulkan idle edits use the saved GPU key without resolving the tool or enumerating devices",()=>
        {
            var s=Config("idle-vulkan");s.Container="mkv";s.Codec="FFV1";s.DirectEncoder="Vulkan";
            // Invalid on Windows so even a path lookup would fail this test.
            s.ToolsFolder="invalid\0folder";s.Ffv1VulkanDevice="saved|1234|1";
            s.Ffv1Slices=4;s.Ffv1GpuAsyncDepth=2;
            string idle=EncoderPreflight.PollKey(s);
            foreach(Action<Settings> edit in new Action<Settings>[] {
                x=>x.Ffv1VulkanDevice="",x=>x.Ffv1VulkanDevice="saved|1234|0",x=>x.ToolsFolder="other",
                x=>x.Ffv1GpuAsyncDepth=3,x=>x.Ffv1Slices=6,x=>x.Ffv1Crc=!x.Ffv1Crc,
                x=>x.Fps++,x=>x.FixedFps=!x.FixedFps,x=>x.Area=new Rectangle(0,0,640,480)})
            {
                var copy=s.Snapshot();edit(copy);
                if(EncoderPreflight.PollKey(copy)==idle)throw new Exception("Missed Vulkan edit");
            }
            s.Area=new Rectangle(-120,150,320,240);s.Microphone=!s.Microphone;
            if(s.Ffv1VulkanDevice!="saved|1234|1"||EncoderPreflight.PollKey(s)!=idle)
                throw new Exception("Unexpected selection change or invalidation");
        });
        Check("Automatic encoder timing follows fixed FPS and container changes",()=>
        {
            var s=Config("automatic-timing");s.EncodingMode="Automatic";s.Hardware=false;s.Codec="H264";
            var fixedMp4=s.Snapshot();fixedMp4.Container="mp4";fixedMp4.FixedFps=true;
            var variableMp4=fixedMp4.Snapshot();variableMp4.FixedFps=false;
            var avi=variableMp4.Snapshot();avi.Container="avi";
            List<string> Options(Settings config)=>AutomaticOverlayEncoding.Resolve(config).GetAwaiter().GetResult().Options;
            static string FpsMode(List<string> options)=>options[options.IndexOf("-fps_mode")+1];
            if(FpsMode(Options(fixedMp4))!="cfr"||FpsMode(Options(variableMp4))!="passthrough"||
                FpsMode(Options(avi))!="cfr"||FpsMode(Options(variableMp4))!="passthrough")
                throw new Exception("Cached timing mode leaked into a different recording");
            Options(variableMp4).Clear();
            if(FpsMode(Options(variableMp4))!="passthrough")throw new Exception("Caller modified cached options");
        });
        Check("Explicit invalidation reruns a successful check",()=>
        {
            int count=0;var cache=new EncoderPreflight(s=>{count++;return Task.CompletedTask;});var settings=Config("invalidate");
            cache.Resolve(settings).GetAwaiter().GetResult();cache.Invalidate(settings);cache.Resolve(settings).GetAwaiter().GetResult();if(count!=2)throw new Exception("Stale success retained");
        });
        Check("UI debounces edits and never replaces a running warmup with stale settings",()=>
        {
            using var form=new MainForm(Config("debounce"),preview:true);form.Show();Application.DoEvents();var release=new TaskCompletionSource();int count=0;
            form.preflight=new EncoderPreflight(async s=>{Interlocked.Increment(ref count);await release.Task.ConfigureAwait(false);});
            form.PollEncoderPreflight();if(count!=0)throw new Exception("No debounce");
            typeof(MainForm).GetField("preflightChangedAt",Flags)!.SetValue(form,Stopwatch.GetTimestamp()-Stopwatch.Frequency);
            form.PollEncoderPreflight();var original=form.PreflightSettings()!;var first=form.preflight.Get(original);
            var inputs=(Dictionary<string,Control>)typeof(MainForm).GetField("inputs",Flags)!.GetValue(form)!;((QualityPicker)inputs["Quality"]).Value=30;
            form.PollEncoderPreflight(immediate:true);release.SetResult();first.GetAwaiter().GetResult();if(count!=1)throw new Exception("Queued obsolete checks");
            form.PollEncoderPreflight(immediate:true);form.preflight.Resolve(form.PreflightSettings()!).GetAwaiter().GetResult();if(count!=2)throw new Exception("New value not warmed");form.Close();
        });
        Check("Probes are serialized and completed choices remain reusable",()=>
        {
            int active=0,max=0,count=0;var cache=new EncoderPreflight(async s=>{int n=Interlocked.Increment(ref active);max=Math.Max(max,n);Interlocked.Increment(ref count);await Task.Delay(20).ConfigureAwait(false);Interlocked.Decrement(ref active);});
            var a=Config("serial");var b=a.Snapshot();b.Quality=30;Task.WhenAll(cache.Get(a),cache.Get(b)).GetAwaiter().GetResult();cache.Resolve(a).GetAwaiter().GetResult();if(max!=1||count!=2)throw new Exception("Parallel or repeated probe");
        });
        foreach(string language in new[]{"ko-KR","en-US"})Check(language+": UI warmup uses unsaved current settings; preview/automatic/audio do not probe",()=>
        {
            var settings=Config("ui-"+language);settings.Language=language;settings.Save();byte[] before=File.ReadAllBytes(settings.ConfigPath);
            using var form=new MainForm(settings,preview:true);int count=0;form.preflight=new EncoderPreflight(s=>{Interlocked.Increment(ref count);return Task.CompletedTask;});
            form.Show();Application.DoEvents();if(count!=0)throw new Exception("Preview background probe");
            var inputs=(Dictionary<string,Control>)typeof(MainForm).GetField("inputs",Flags)!.GetValue(form)!;
            ((QualityPicker)inputs["Quality"]).Value=42;((NumericUpDown)inputs["Fps"]).Value=90;
            var current=form.PreflightSettings()??throw new Exception("No snapshot");if(current.Quality!=42||current.Fps!=90||settings.Quality!=60||!before.SequenceEqual(File.ReadAllBytes(settings.ConfigPath)))throw new Exception("UI saved/mutated settings");
            form.PollEncoderPreflight(immediate:true);form.preflight.Resolve(current).GetAwaiter().GetResult();form.PollEncoderPreflight(immediate:true);if(count!=1)throw new Exception("UI cache");
            ((RadioButton)inputs["AutomaticMode"]).Checked=true;if(form.PreflightSettings()!=null)throw new Exception("Automatic warmed");((RadioButton)inputs["DirectMode"]).Checked=true;form.SelectAudioOnly();if(form.PreflightSettings()!=null)throw new Exception("Audio warmed");form.Close();
        });
        Check("Actual recording reuses warmed CPU check",()=>
        {
            var settings=Config("record");settings.Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location,new Size(320,240));settings.Fps=30;settings.FixedFps=true;
            settings.OutputFolder=Path.Combine(directory,"record");Directory.CreateDirectory(settings.OutputFolder);
            var warm=EncoderPreflight.Shared.Get(settings);var prepared=warm.GetAwaiter().GetResult();if(prepared.Error is not null)throw prepared.Error;
            using var session=new DirectRecordingSession(settings,()=>new Frames());var done=new TaskCompletionSource<(bool Ok,string Message)>();session.Completed+=(ok,message)=>done.TrySetResult((ok,message));
            session.Start();if(!session.Active||!ReferenceEquals(warm,EncoderPreflight.Shared.Get(settings)))throw new Exception("Start did not retain warmed plan");
            Thread.Sleep(220);session.Stop();var result=done.Task.WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();if(!result.Ok||session.Frames<1)throw new Exception(result.Message);
            var file=Directory.GetFiles(settings.OutputFolder,"*.mp4").Single();if(new FileInfo(file).Length==0||Directory.GetFiles(settings.OutputFolder,"*.txt").Length!=0)throw new Exception("Output");
            var decode=RecordingSession.RunFfmpeg(new List<string>{"-v","error","-i",file,"-f","null","-"},20).GetAwaiter().GetResult();if(decode.Code!=0)throw new Exception(decode.Log);
        });
        Check("Real CPU preflight reuse; elapsed measurements",()=>
        {
            var timings=new List<object>();
            {
                var settings=Config("actual");var cache=new EncoderPreflight();var watch=Stopwatch.StartNew();var warm=cache.Get(settings);var result=warm.GetAwaiter().GetResult();double first=watch.Elapsed.TotalMilliseconds;
                if(result.Error is not null)throw result.Error;
                watch.Restart();var ready=cache.Resolve(settings);if(!ready.IsCompletedSuccessfully)throw new Exception("Warm result waited");ready.GetAwaiter().GetResult();double cached=watch.Elapsed.TotalMilliseconds;
                if(!ReferenceEquals(warm,cache.Get(settings)))throw new Exception("Real duplicate");timings.Add(new{precheckMs=first,cachedResolveMs=cached});
            }
            File.WriteAllText(Path.Combine(directory,"timings.json"),JsonSerializer.Serialize(timings,new JsonSerializerOptions{WriteIndented=true}));
        });
    }
}
