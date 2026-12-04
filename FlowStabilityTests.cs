using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class FlowStabilityTests
{
    const BindingFlags F=BindingFlags.NonPublic|BindingFlags.Instance;
    static string tools="";
    static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,F)!.GetValue(o)!;
    static object? Call(object o,string n,params object?[] args)=>o.GetType().GetMethods(F).Single(m=>m.Name==n&&m.GetParameters().Length==args.Length&&m.GetParameters().Select((p,i)=>args[i] is null||p.ParameterType.IsInstanceOfType(args[i])).All(x=>x)).Invoke(o,args);
    static void Need(bool condition,string message){if(!condition)throw new Exception(message);}
    static void Pump(int ms){var time=Stopwatch.StartNew();while(time.ElapsedMilliseconds<ms){Application.DoEvents();Thread.Sleep(5);}}
    static void Until(Func<bool> condition,int ms=15000){var time=Stopwatch.StartNew();while(!condition()){if(time.ElapsedMilliseconds>ms)throw new TimeoutException("Flow test wait");Pump(10);}}
    static T Await<T>(Task<T> task){Until(()=>task.IsCompleted,30000);return task.GetAwaiter().GetResult();}
    static void Await(Task task){Until(()=>task.IsCompleted,30000);task.GetAwaiter().GetResult();}
    sealed class Frames:DirectRecordingSession.IFrameSource{int frame;public int Read(byte[] p){Thread.Sleep(15);int n=++frame;for(int i=0;i<p.Length;i+=4){p[i]=(byte)(n%180);p[i+1]=100;p[i+2]=35;p[i+3]=255;}return 1;}public void MoveTo(Point p){}public void Dispose(){}}
    sealed class Camera:IWebcamFrames{public int Width=>64;public int Height=>48;public int Fps=>15;public async Task Read(byte[] p,CancellationToken ct){await Task.Delay(30,ct);Array.Fill(p,(byte)80);}public void Dispose(){}}
    static void Key(MainForm main,int id){var m=Message.Create(main.Handle,0x312,(IntPtr)id,IntPtr.Zero);typeof(MainForm).GetMethod("WndProc",F)!.Invoke(main,[m]);}
    internal static void Run(string root,string? toolsFolder=null)
    {
        root=Path.GetFullPath(root);tools=Path.GetFullPath(toolsFolder??Path.Combine(AppContext.BaseDirectory,"tools"));Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        Settings Config(string name){string folder=Path.Combine(root,name);Directory.CreateDirectory(folder);return new(Path.Combine(folder,"profile.ini")){OutputFolder=folder,ToolsFolder=tools,EncodingMode="Direct",DirectEncoder="CPU",H264SoftwareEncoder="x264",Fps=10,FixedFps=true,Area=new Rectangle(80,100,320,240),SystemAudio=false,Microphone=false,Webcam=false,Mode="화면만",StartKey="",PauseKey="",ScreenshotKey="",HideKey="",RegionScreenshotKey="",RegionCropScreenshotKey="",DirectXScreenshotKey="",FullScreenScreenshotKey="",MenuKey="",StopFreeSpaceMB=1};}
        void Check(string name,Action run){try{run();results.Add(new{name,passed=true});}catch(Exception error){results.Add(new{name,passed=false,error=error.ToString()});}File.WriteAllText(Path.Combine(root,"results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Check("Game target overlays hide, follow, disappear and restore without losing preferences",()=>
        {
            var s=Config("overlays");s.TextOverlayEnabled=s.TextOverlayShowPreview=s.Webcam=s.WebcamShowPreview=s.DrawingEnabled=true;s.TextOverlay=s.TextOverlay with{Text="OVERLAY",X=0,Y=0};
            using var main=new MainForm(s,preview:true);main.Show();Pump(30);typeof(MainForm).GetField("preview",F)!.SetValue(main,false);
            // No real keys, camera, or game hooking are used in this UI geometry check.
            var live=Field<WebcamLivePreview>(main,"webcamLive");live.SourceFactory=_=>new Camera();live.ExcludeCapture=_=>true;s.WebcamDevice="synthetic";s.Drawing.Commit(new DrawingItem(DrawingTool.Line,[new PointF(.1f,.2f),new PointF(.8f,.7f)],new DrawingStyle(Color.Red.ToArgb())));main.RegisterHotkey=(_,_,_,_)=>true;
            void Update(){Call(main,"RefreshTextPreview");Call(main,"RefreshWebcamLivePreview");Call(main,"UpdateDrawing");}
            var text=Field<TextOverlayWindow>(main,"textWindow");var draw=Field<DrawingController>(main,"drawingController");
            Update();Until(()=>{Update();return live.Window?.Visible==true;});Need(text.Visible&&draw.Toolbar.Visible,"Initial overlays missing");
            Call(main,"SelectAutomaticGame");Update();Need(!text.Visible&&live.Window?.Visible!=true&&!draw.Toolbar.Visible&&Field<System.Collections.IEnumerable>(draw,"ink").Cast<DrawingInkWindow>().All(w=>!w.Visible),"Untargeted DX overlays remained");
            using var target=new Form{Text="Synthetic overlay target",StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(400,180,400,300)};target.Show();Pump(30);
            s.CaptureWindowHandle=target.Handle.ToInt64();s.CaptureWindowProcessId=Environment.ProcessId;s.CaptureWindowClientOnly=true;
            Update();Until(()=>{Update();return live.Window?.Visible==true;});Need(text.Visible&&draw.Toolbar.Visible,"Resolved overlays not restored");
            Need(main.TryOverlayPreviewBounds(out var first),"Target bounds unavailable");Need(text.Left>=first.Left&&text.Left<first.Right,"Text not at game");
            target.Left+=70;Update();Need(main.TryOverlayPreviewBounds(out var moved)&&moved.Left==first.Left+70&&text.Left>=moved.Left,"Moved game not followed");
            target.Hide();Update();Need(!text.Visible&&live.Window?.Visible!=true&&!draw.Toolbar.Visible,"Hidden target overlays remained");
            target.Show();Update();target.Close();Update();Need(!text.Visible&&live.Window?.Visible!=true&&!draw.Toolbar.Visible,"Destroyed target overlays remained");
            Need(s.TextOverlayEnabled&&s.Webcam&&s.DrawingEnabled&&s.TextOverlayShowPreview&&s.WebcamShowPreview&&s.Drawing.Snapshot.Items.Length==1&&s.Drawing.Snapshot.Items[0].Points[0]==new PointF(.1f,.2f),"Preferences or drawing cleared");
            s.CaptureTarget="Rectangle";Update();Until(()=>{Update();return live.Window?.Visible==true;});Need(text.Visible&&draw.Toolbar.Visible,"Rectangle overlays not restored");
            typeof(MainForm).GetField("preview",F)!.SetValue(main,true);main.Close();
        });
        Check("Settings preparation + recording, screenshot, pause and error log remain usable",()=>
        {
            var s=Config("simultaneous");using var main=new MainForm(s,preview:true);main.Show();Pump(30);
            main.RecordingSessionFactory=current=>new DirectRecordingSession(current,()=>new Frames());
            main.ScreenshotFrameSource=request=>Enumerable.Repeat((byte)110,checked(request.Area.Width*request.Area.Height*4)).ToArray();
            Call(main,"OpenAdvancedSettings",0);var dialog=Field<EncoderSettingsForm>(main,"activeEncoderSettings");Need(!dialog.SettingsReady,"Did not exercise deferred startup");
            Key(main,1);Until(()=>Field<IRecordingSession?>(main,"session")?.Active==true);Need(!dialog.Tabs.Enabled&&!dialog.Save.Enabled,"Busy settings not locked");
            Key(main,4);Until(()=>main.ScreenshotTask?.IsCompleted==true);main.ScreenshotTask!.GetAwaiter().GetResult();
            Key(main,2);Need(Field<IRecordingSession>(main,"session").Paused,"Pause shortcut blocked");Key(main,2);
            main.SetStatus("synthetic recoverable warning",forceDialog:true);
            Key(main,1);Until(()=>Field<IRecordingSession?>(main,"session") is not {Active:true} and not {Finalizing:true});
            Until(()=>dialog.SettingsReady&&!dialog.RecordingBusy);Need(dialog.Tabs.Enabled,"Settings not restored after save");Need(Directory.GetFiles(s.OutputFolder,"*.png").Length==1,"Screenshot not saved");Need(Directory.GetFiles(s.OutputFolder,"*.mp4").Length==1,"Recording not saved");
            dialog.Close();main.Close();
        });
        Check("Settings reopen profiling with real main-window ownership",()=>
        {
            var s=Config("reopen");using var main=new MainForm(s,preview:true);main.Show();Pump(20);var times=new List<object>();
            for(int i=0;i<6;i++){var sw=Stopwatch.StartNew();Call(main,"OpenAdvancedSettings",0);double open=sw.Elapsed.TotalMilliseconds;var dialog=Field<EncoderSettingsForm>(main,"activeEncoderSettings");Until(()=>dialog.SettingsReady);double ready=sw.Elapsed.TotalMilliseconds;dialog.Close();Until(()=>Field<EncoderSettingsForm?>(main,"activeEncoderSettings") is null);times.Add(new{i,openMs=open,readyMs=ready,closeMs=sw.Elapsed.TotalMilliseconds-ready});Pump(30);}
            File.WriteAllText(Path.Combine(s.OutputFolder,"timings.json"),JsonSerializer.Serialize(times,new JsonSerializerOptions{WriteIndented=true}));main.Close();
        });
        Check("Early legacy preparation is shared per architecture",()=>
        {
            string folder=Path.GetDirectoryName(typeof(D3D12HookConnection).Assembly.Location)!;
            foreach(string arch in new[]{"x86","x64"}){string host=Path.Combine(folder,$"GameHookHost.{arch}.exe");var first=D3D12HookConnection.PrepareLegacyHost(host);Need(ReferenceEquals(first,D3D12HookConnection.PrepareLegacyHost(host)),"Preparation duplicated");Await(first);}
        });
        Check("A late final-name collision preserves the occupied path and saves video under a new name",()=>
        {
            var s=Config("blocked-final");ToolPaths.Configure(s);string blocked="";
            using(var recording=new DirectRecordingSession(s,()=>new Frames()))
            {
                var completion=new TaskCompletionSource<(bool,string)>();recording.Completed+=(ok,message)=>completion.TrySetResult((ok,message));recording.Start();Until(()=>recording.Frames>=8);
                blocked=Field<OutputName>(recording,"outputName").Path;Directory.CreateDirectory(blocked);
                recording.Stop();var result=Await(completion.Task);
                string saved=result.Item2.Split('\n')[0];
                Need(result.Item1&&saved!=blocked&&File.Exists(saved)&&Directory.Exists(blocked),"Late destination collision was mishandled");
                Await(FinalRecordingMux.RequireVideo(saved));
            }
            Directory.Delete(blocked);
            using(var recording=new DirectRecordingSession(s,()=>new Frames())){var done=new TaskCompletionSource<bool>();recording.Completed+=(ok,_)=>done.TrySetResult(ok);recording.Start();Until(()=>recording.Frames>=5);recording.Stop();Need(Await(done.Task),"Next recording failed");}
        });
        foreach(string timing in new[]{"During","After"})Check($"Fixed 1 FPS MP4 retains one video frame and {timing} audio on a short stop",()=>
        {
            var s=Config("short-cfr-"+timing);
            s.Fps=1;s.Container="mp4";s.AudioCodec="AAC";s.AudioCompressionTiming=timing;s.SystemAudio=true;s.Mode="화면+소리";s.SampleRate=48000;
            ToolPaths.Configure(s);
            AudioCaptureSession? audio=null;
            using var recording=new DirectRecordingSession(s,()=>new Frames(),(cfg,path)=>audio=new(cfg,path,[new NAudio.Wave.WaveFormat(48000,16,2)]));
            var completed=new TaskCompletionSource<(bool Ok,string Path)>(TaskCreationOptions.RunContinuationsAsynchronously);
            recording.Completed+=(ok,path)=>completed.TrySetResult((ok,path));
            recording.Start();
            while(recording.Elapsed<TimeSpan.FromMilliseconds(640))
            {
                audio!.FeedForTest(0,new byte[480*4]);
                Pump(10);
            }
            recording.Stop();
            var result=Await(completed.Task);Need(result.Ok,result.Path);
            string path=result.Path.Split('\n')[0];
            var probe=Await(RecordingRecovery.Run(ToolPaths.Ffprobe,["-v","error","-count_frames",
                "-show_entries","stream=codec_type,nb_read_frames","-of","json",path],CancellationToken.None));
            using var doc=JsonDocument.Parse(probe.Output);
            var streams=doc.RootElement.GetProperty("streams").EnumerateArray().ToArray();
            Need(streams.Single(x=>x.GetProperty("codec_type").GetString()=="video").GetProperty("nb_read_frames").GetString()=="1"&&
                int.Parse(streams.Single(x=>x.GetProperty("codec_type").GetString()=="audio").GetProperty("nb_read_frames").GetString()!)>0,
                "Short fixed FPS recording dropped a track or added an extra video frame");
        });
        Check("Encoder termination reports failure, retains source and permits another recording",()=>
        {
            var s=Config("encoder-exit");
            using(var recording=new DirectRecordingSession(s,()=>new Frames()))
            {
                var completed=new TaskCompletionSource<(bool,string)>();recording.Completed+=(ok,message)=>completed.TrySetResult((ok,message));recording.Start();Until(()=>recording.Frames>=12);
                Field<Process>(recording,"encoder").Kill();var result=Await(completed.Task);Need(!result.Item1&&!string.IsNullOrWhiteSpace(result.Item2),"Encoder exit not reported");
            }
            Need(Directory.GetFiles(s.OutputFolder,"*.video.source.mkv").Length==1,"Encoder exit source discarded");
            using(var recording=new DirectRecordingSession(s,()=>new Frames())){var done=new TaskCompletionSource<bool>();recording.Completed+=(ok,_)=>done.TrySetResult(ok);recording.Start();Until(()=>recording.Frames>=5);recording.Stop();Need(Await(done.Task),"Retry after encoder exit failed");}
        });
        Check("Missing tools offers preparation without creating a tools folder on cancel",()=>
        {
            var s=Config("missing-tools");s.ToolsFolder=Path.Combine(s.OutputFolder,"absent-tools");Need(FfmpegInstaller.Missing(s),"Missing tools not detected");
            using var dialog=new FfmpegSetupForm(s);dialog.Show();Pump(30);Need(dialog.Controls.Count>0,"Tool dialog missing");dialog.Close();Need(!Directory.Exists(s.ToolsFolder),"Tools folder created without download");
        });
        Check("Recovery preserves original after tool failure/cancel and succeeds on retry",()=>
        {
            var s=Config("recovery");ToolPaths.Configure(s);string source=Path.Combine(s.OutputFolder,"rec.video.source.mkv");
            var made=Await(RecordingRecovery.Run(ToolPaths.Ffmpeg,["-hide_banner","-y","-f","lavfi","-i","testsrc2=size=160x120:rate=10:duration=1.2","-c:v","libx264","-an",source],CancellationToken.None));Need(made.Code==0,made.Error);
            var before=File.ReadAllBytes(source);var candidate=RecordingRecovery.Scan(s.OutputFolder).Single();var missing=s.Snapshot();missing.ToolsFolder=Path.Combine(root,"no-tools");bool failed=false;
            try{Await(RecordingRecovery.Recover(candidate,null,CancellationToken.None,missing));}catch(FileNotFoundException){failed=true;}Need(failed&&File.ReadAllBytes(source).SequenceEqual(before),"Failure damaged source");
            using(var ct=new CancellationTokenSource()){ct.Cancel();bool canceled=false;try{Await(RecordingRecovery.Recover(candidate,null,ct.Token,s));}catch(OperationCanceledException){canceled=true;}Need(canceled&&File.ReadAllBytes(source).SequenceEqual(before),"Cancellation damaged source");}
            var done=Await(RecordingRecovery.Recover(candidate,null,CancellationToken.None,s));Need(File.Exists(done.Path)&&File.ReadAllBytes(source).SequenceEqual(before),"Recovery did not preserve source");
            var decode=Await(RecordingRecovery.Run(ToolPaths.Ffmpeg,["-v","error","-i",done.Path,"-f","null","-"],CancellationToken.None));Need(decode.Code==0,decode.Error);
        });
        Console.WriteLine($"Flow checks={results.Count}; failures={results.Count(x=>!(bool)x.GetType().GetProperty("passed")!.GetValue(x)!)}");
        Environment.ExitCode=results.Any(x=>!(bool)x.GetType().GetProperty("passed")!.GetValue(x)!)?1:0;
    }
}
