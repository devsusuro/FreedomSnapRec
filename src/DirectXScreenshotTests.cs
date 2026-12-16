using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class DirectXScreenshotTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Require(bool value,string why){if(!value)throw new IOException(why);}
    static void Pump()=>Application.DoEvents();
    static void Wait(Task task){var clock=Stopwatch.StartNew();while(!task.IsCompleted&&clock.ElapsedMilliseconds<30000){Pump();Thread.Sleep(10);}Require(task.IsCompleted,"UI capture timed out");task.GetAwaiter().GetResult();}
    internal static void Run(string root,bool focused=false,bool prewarm=false)
    {
        Directory.CreateDirectory(root);
        var events=new System.Collections.Concurrent.ConcurrentQueue<object>();
        var clock=Stopwatch.StartNew();
        GameConnectionTiming.PreparationTrace=(phase,path,remainingMs)=>
            events.Enqueue(new{elapsedMs=clock.Elapsed.TotalMilliseconds,phase,host=Path.GetFileName(path),remainingMs});
        try
        {
            if(prewarm)D3D12HookConnection.Warmup();
            RunCases(root,focused);
        }
        finally
        {
            GameConnectionTiming.PreparationTrace=null;
            File.WriteAllText(Path.Combine(root,"directx-preparation.json"),JsonSerializer.Serialize(
                new{prewarm,workMs=GameConnectionTiming.WorkMilliseconds,events=events.ToArray()},new JsonSerializerOptions{WriteIndented=true}));
        }
    }
    static void RunCases(string root,bool focused)
    {
        L.Load("ko-KR");var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});Environment.ExitCode=1;}File.WriteAllText(Path.Combine(root,"results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config()=>new(Path.Combine(root,Guid.NewGuid()+".ini")){OutputFolder=root,ToolsFolder=Path.GetFullPath("outputs/FreedomSnapRec/tools"),CaptureTarget="GameWindow",CaptureWindowClientOnly=true,Codec="HEVC",H265SoftwareEncoder="x265",EncodingMode="Direct",DirectEncoder="CPU",SystemAudio=false,Microphone=false,Webcam=false,Cursor=false};
        Check("Hotkey default / INI persistence / unique registered ID",()=>{
            var s=Config();Require(s.DirectXScreenshotKey=="","Default");s.DirectXScreenshotKey="Ctrl+Alt+F9";s.Save();Require(new Settings(s.ConfigPath).DirectXScreenshotKey==s.DirectXScreenshotKey,"INI roundtrip");
        });
        Check("Cursor scales to the image and follows the cropped display bounds",()=>{
            var display=new Rectangle(100,50,320,180);var size=new Size(160,90);
            var cursor=ScreenshotCursorSnapshot.MapIcon(display,size,new Point(340,170),new Point(4,6),new Size(12,16));
            Require(cursor==new Rectangle(118,57,6,8),"Scaled icon position, hotspot or size");
            var drawArea=new Rectangle(140,50,240,180);
            Require(DirectXScreenshot.RasterDisplayBounds(new Size(640,480),display,drawArea)==drawArea&&
                DirectXScreenshot.RasterDisplayBounds(size,display,drawArea)==display,"DirectDraw render area");
            var bounds=new Rectangle(100,50,160,90);
            var buffer=new byte[160*90*4];buffer[(16*160+20)*4]=255;
            var image=new DirectXImage(bounds,buffer,false){DisplayBounds=display};
            var cropped=DirectXScreenshot.TrimWindowPadding(image,new Rectangle(116,62,128,64));
            Require(cropped.DisplayBounds==new Rectangle(132,74,256,128),"Cropped display bounds");
            var clipped=ScreenshotCursorSnapshot.MapIcon(cropped.DisplayBounds,cropped.Bounds.Size,
                new Point(132,74),new Point(4,6),new Size(12,16));
            Require(Rectangle.Intersect(new Rectangle(Point.Empty,cropped.Bounds.Size),clipped)==new Rectangle(0,0,4,5),
                "Cursor clipping at cropped edge");
        });
        var cases=new List<(string Arch,string Api,string Mode,string Vendor)>();
        foreach(var arch in new[]{"x64","x86"}){
            foreach(var api in new[]{"draw1","draw2","draw4","draw7","9","9ex","10","10.1","11"})cases.Add((arch,api,"sdr",""));
            if(arch=="x86")cases.Add((arch,"8","sdr",""));
            foreach(var vendor in new[]{"NVIDIA","AMD"})foreach(var mode in new[]{"sdr","sdr10","fp16","pq"})cases.Add((arch,"12",mode,vendor));
            foreach(var mode in new[]{"fp16","pq"})cases.Add((arch,"11hdr",mode,"NVIDIA"));
        }
        foreach(var test in cases.Where(t=>!focused||(t.Arch=="x64"&&((t.Api=="12"&&t.Vendor=="NVIDIA"&&t.Mode is "sdr" or "fp16")||(t.Api=="11hdr"&&t.Mode=="fp16")))))Check($"{test.Arch} DX{test.Api} {test.Mode} {test.Vendor} screenshot",()=>{
            bool hdr=test.Mode is "fp16" or "pq";string executable=test.Api.StartsWith("draw")?"DirectDrawCaptureSample":test.Api=="12"?"GameHdrDx12Sample":test.Api=="11hdr"?"GameHdrDx11Sample":"LegacyOverlaySample";
            string path=Path.Combine(AppContext.BaseDirectory,$"{executable}.{test.Arch}.exe");
            if(test.Api=="11hdr")path=Path.GetFullPath($"outputs/Codex_Docs/검증자료/DxHdrStages5_6/paced-samples/{executable}.{test.Arch}.exe");
            var info=new ProcessStartInfo(path,hdr||test.Api=="12"?test.Mode+" "+test.Vendor:""){UseShellExecute=false};
            if(test.Api.StartsWith("draw"))info.Environment["SNAPREC_DRAW_API"]=test.Api[4..];else info.Environment["SNAPREC_LEGACY_API"]=test.Api;
            using var process=Process.Start(info)!;
            try{
                var clock=Stopwatch.StartNew();IntPtr window=IntPtr.Zero;
                while(clock.ElapsedMilliseconds<8000&&!process.HasExited){process.Refresh();window=process.MainWindowHandle;if(window!=IntPtr.Zero&&WindowCapture.TryClientBounds(window,out _))break;Thread.Sleep(20);}
                Require(window!=IntPtr.Zero&&!process.HasExited,"Fixture unavailable");
                var s=Config();s.H265Hdr=hdr;s.CaptureWindowHandle=window.ToInt64();s.CaptureWindowProcessId=process.Id;
                var original=s.Snapshot();long reserved=0;
                var image=DirectXScreenshot.Read(s,bytes=>{reserved=bytes;return true;});
                Require(reserved>=image.Pixels.Length&&image.Pixels.Length==image.Bounds.Width*image.Bounds.Height*4,"Byte budget/size");
                Require(image.ToneMapped==hdr,"HDR source selection");Require(s.Area==original.Area&&s.CaptureWindowHandle==original.CaptureWindowHandle&&s.H265Hdr==original.H265Hdr,"Source settings mutated");
                for(int i=3;i<image.Pixels.Length;i+=4)Require(image.Pixels[i]==255,"Non-opaque pixel");
                Require(image.Pixels.Where((_,i)=>i%4!=3).Any(x=>x>20),"Black image");
                foreach(string format in new[]{"PNG","JPG"}){
                    var request=new ScreenshotRequest(image.Bounds,window,"DirectX",false,root,format,95,444,Prefix:$"{test.Arch}-{test.Api}-{test.Mode}-{test.Vendor}-");
                    string saved=ScreenshotService.Save(request,image.Pixels);using var bitmap=new Bitmap(saved);Require(bitmap.Size==image.Bounds.Size,"Saved dimensions");
                    var expected=image.Pixels;var actual=bitmap.GetPixel(2,2);int off=(2*bitmap.Width+2)*4;int tolerance=format=="PNG"?0:6;
                    Require(Math.Abs(actual.R-expected[off+2])<=tolerance&&Math.Abs(actual.G-expected[off+1])<=tolerance&&Math.Abs(actual.B-expected[off])<=tolerance,"Saved color channels");
                }
                // With a live owner, taking a screenshot must not stop its stream.
                using(var connection=D3D12HookConnection.Open(s)){
                    s.Area=hdr?GameHdrGameSource.Prepare(s):D3D12GameSource.Prepare(s);
                    using DirectRecordingSession.IFrameSource source=hdr?new GameHdrGameSource(s):new D3D12GameSource(s);
                    var pixels=new byte[s.Area.Width*s.Area.Height*(hdr?8:4)];source.Read(pixels);
                    var borrowed=DirectXScreenshot.Read(s,_=>true);Require(borrowed.Bounds.Size==s.Area.Size,"Borrow dimensions");
                    if(test.Api=="12"&&test.Arch=="x64"&&test.Mode=="sdr"&&test.Vendor=="NVIDIA")
                    {try{DirectXScreenshot.Read(s,_=>false);throw new InvalidOperationException("Ignored queue refusal");}catch(IOException){} }
                    clock.Restart();bool read=false;while(clock.ElapsedMilliseconds<1500){if(source.Read(pixels)>0){read=true;break;}Thread.Sleep(10);}Require(read,"Screenshot stopped owner's capture");
                }
                Require(!process.HasExited,"Target exited");
                if(test.Arch=="x64"&&((test.Api=="12"&&test.Vendor=="NVIDIA"&&test.Mode is "sdr" or "fp16")||(test.Api=="11hdr"&&test.Mode=="fp16")))
                    Recording(s,root,test.Api+"-"+test.Mode);
                if(test.Api=="12"&&test.Arch=="x64"&&test.Mode=="sdr"&&test.Vendor=="NVIDIA")Ui(s,window,root,Check);
            }finally{if(!process.HasExited){process.CloseMainWindow();if(!process.WaitForExit(2000)){process.Kill();process.WaitForExit(2000);}}}
        });
        Check("Cancellation and queue refusal release owned connection",()=>{
            using var cancelled=new CancellationTokenSource();cancelled.Cancel();try{DirectXScreenshot.Read(Config(),_=>true,cancelled.Token);throw new IOException("Ignored cancellation");}catch(OperationCanceledException){}
        });
    }
    static void Recording(Settings original,string root,string name)
    {
        var s=original.Snapshot();s.OutputFolder=Path.Combine(root,"recording-"+name);Directory.CreateDirectory(s.OutputFolder);s.Container="mkv";s.Mode="화면만";s.Fps=10;s.FixedFps=true;s.HdrConversionGpu="";
        using var recording=new DirectRecordingSession(s,()=>DirectRecordingSession.CreateFrameSource(s),validateHdrMonitor:false);
        var completed=new TaskCompletionSource<(bool,string)>();recording.Completed+=(ok,message)=>completed.TrySetResult((ok,message));recording.Start();
        try{
            var clock=Stopwatch.StartNew();while(recording.Frames<2&&clock.ElapsedMilliseconds<8000){Pump();Thread.Sleep(20);}Require(recording.Frames>=2,"Recording never started");
            int before=recording.Frames;var capture=Task.Run(()=>DirectXScreenshot.Read(s,_=>true));Wait(capture);Require(capture.Result.Pixels.Length>0,"No recording screenshot");
            recording.TogglePause();var paused=Task.Run(()=>DirectXScreenshot.Read(s,_=>true));Wait(paused);recording.TogglePause();
            clock.Restart();while(recording.Frames<=before&&clock.ElapsedMilliseconds<3000){Pump();Thread.Sleep(20);}Require(recording.Frames>before,"Recording did not continue after screenshot");
        }finally{recording.Stop();}
        Wait(completed.Task);Require(completed.Task.Result.Item1,"Recording finalize failed: "+completed.Task.Result.Item2);
    }
    static void Ui(Settings s,IntPtr window,string root,Action<string,Action> check)
    {
        check("UI hotkey and button save three images, defer REC until acquisition but allow it during save",()=>{
            s=s.Snapshot();
            var shots=new ScreenshotTestFiles(s,root);
            s.CaptureTarget="Rectangle";s.StartKey=s.ScreenshotKey=s.PauseKey=s.HideKey="";
            using var form=new MainForm(s,preview:true);form.Show();form.ForegroundWindowSource=()=>window;
            var inputs=(Dictionary<string,Control>)typeof(MainForm).GetField("inputs",Flags)!.GetValue(form)!;
            Require(inputs.ContainsKey("DirectXScreenshotKey"),"Missing hotkey control");Require(inputs["DirectXScreenshotKey"].Parent!.Top<inputs["ActiveWindowScreenshotKey"].Parent!.Top,"Wrong row order");
            form.RegisterHotkey=(_,_,_,_)=>true;
            var method=typeof(MainForm).GetMethod("ShortcutId",BindingFlags.Static|BindingFlags.NonPublic)!;Require((int)method.Invoke(null,["DirectXScreenshotKey",99])! ==30,"Hotkey ID");
            var request=typeof(MainForm).GetMethod("RequestDirectXScreenshot",Flags)!;
            var hotkeyMessage=Message.Create(form.Handle,0x312,(IntPtr)30,IntPtr.Zero);
            typeof(MainForm).GetMethod("WndProc",Flags)!.Invoke(form,[hotkeyMessage]);
            var first=form.ScreenshotTask??throw new IOException("Hotkey dispatch failed");
            request.Invoke(form,[false]);
            Require(ReferenceEquals(first,form.ScreenshotTask),"Duplicate request");
            Wait(first);shots.RequireNext(s.ScreenshotFormat);
            Require(s.CaptureTarget=="Rectangle"&&s.CaptureWindowHandle==window.ToInt64(),"Global DX capture changed selected target");

            s.CaptureTarget="GameWindow";typeof(MainForm).GetMethod("RefreshScreenshotButton",Flags)!.Invoke(form,null);
            var button=(Button)typeof(MainForm).GetField("screenshot",Flags)!.GetValue(form)!;Require(button.Enabled,"Game screenshot disabled");
            button.PerformClick();
            var second=form.ScreenshotTask??throw new IOException("Screenshot button did not dispatch");
            Require(second!=first,"Screenshot button reused old task");
            Wait(second);shots.RequireNext(s.ScreenshotFormat);

            using var resume=new ManualResetEventSlim();
            using var saveEntered=new ManualResetEventSlim();
            using var allowSave=new ManualResetEventSlim();
            var fake=new FakeSession();form.RecordingSessionFactory=_=>fake;
            form.DirectXFrameSource=(draft,reserve,token)=>{
                Require(resume.Wait(10000,token),"Acquisition gate timed out");
                var frame=DirectXScreenshot.Read(draft,reserve,token);
                fake.FrameReady=true;
                return frame;
            };
            form.screenshotSaves=new ScreenshotSaveQueue((request,pixels,when)=>{
                saveEntered.Set();
                Require(allowSave.Wait(12000),"Save gate timed out");
                return ScreenshotService.Save(request,pixels,when);
            });
            request.Invoke(form,[true]);
            var pending=form.ScreenshotTask;
            try
            {
                Require(pending is { IsCompleted:false }&&pending!=second,"No pending screenshot");
                typeof(MainForm).GetMethod("ToggleRecording",Flags)!.Invoke(form,null);
                Pump();
                Require(!fake.Active,"Recording raced screenshot");
                resume.Set();
                var deadline=Stopwatch.StartNew();
                while((!fake.Active||!saveEntered.IsSet)&&!pending!.IsCompleted&&deadline.ElapsedMilliseconds<6000){Pump();Thread.Sleep(10);}
                // A failed acquisition can legitimately unblock REC without producing a file.
                Require(saveEntered.IsSet,"Third screenshot never reached the save queue");
                Require(!fake.StartedBeforeFrame,"REC started before the frame was ready");
                Require(fake.Active&&!pending!.IsCompleted&&form.screenshotSaves.PendingCount==1,"REC did not start while saving was blocked");
                shots.RequireUnchanged();
            }
            finally
            {
                resume.Set();allowSave.Set();
                if(pending is not null)Wait(pending);
                if(fake.Active)fake.Stop();
            }
            shots.RequireNext(s.ScreenshotFormat);
            Require(form.screenshotSaves.PendingCount==0&&form.screenshotSaves.UsedBytes==0,"Save queue did not drain");
            form.Close();
        });
    }
    sealed class FakeSession:IRecordingSession
    {
        public bool Active{get;private set;}public bool Paused=>false;public bool Finalizing=>false;public int Frames=>0;public TimeSpan Elapsed=>TimeSpan.Zero;
        public event Action<string>? Message{add{}remove{}}public event Action<bool,string>? Completed;
        public volatile bool FrameReady;
        public bool StartedBeforeFrame{get;private set;}
        public void Start(){StartedBeforeFrame|=!FrameReady;Active=true;}
        public void Stop(){Active=false;Completed?.Invoke(true,"");}public void TogglePause(){}public void MoveArea(Rectangle area){}public void Dispose()=>Active=false;
    }
}
