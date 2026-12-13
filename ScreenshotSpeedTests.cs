using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class ScreenshotSpeedTests
{
    sealed class Backend : ScreenshotCaptureWorker.IBackend
    {
        internal int Opens,Closes,Normals,Screens,Reads,Value=1,Failures;internal bool Empty,Direct,NormalFails;
        internal readonly List<int> Threads=new(),Waits=new();internal ManualResetEventSlim? Entered,Release;
        void ThreadCheck(){lock(Threads)Threads.Add(Environment.CurrentManagedThreadId);if(Thread.CurrentThread.GetApartmentState()!=ApartmentState.MTA)throw new Exception("Not MTA");}
        sealed class Session : ScreenshotCaptureWorker.ISession
        {
            readonly Backend backend;internal Session(Backend backend){this.backend=backend;}
            public void Dispose(){backend.ThreadCheck();Interlocked.Increment(ref backend.Closes);}
            public int Read(byte[] pixels,int wait,long after)
            {
                backend.ThreadCheck();backend.Waits.Add(wait);int n=Interlocked.Increment(ref backend.Reads);
                if(after<=0)throw new Exception("Missing frame cutoff");
                if(n==1&&backend.Entered is not null){backend.Entered.Set();if(!backend.Release!.Wait(10000))throw new Exception("Blocked read timeout");return Fill(pixels,77);}
                if(backend.Failures>0){backend.Failures--;return unchecked((int)0x887A0026);}
                return backend.Empty?0:Fill(pixels,backend.Value);
            }
        }
        static int Fill(byte[] p,int value){Array.Fill(p,(byte)value);return 1;}
        static byte[] Bytes(ScreenshotRequest r,int value){var p=new byte[r.Area.Width*r.Area.Height*4];Fill(p,value);return p;}
        public byte[] Normal(ScreenshotRequest r){ThreadCheck();Normals++;if(NormalFails)throw new IOException("Normal failed");return Bytes(r,99);}
        public byte[] ScreenSnapshot(ScreenshotRequest r){ThreadCheck();Screens++;return Bytes(r,88);}
        public byte[]? WindowSnapshot(ScreenshotRequest r){ThreadCheck();return Direct?Bytes(r,66):null;}
        public ScreenshotCaptureWorker.ISession Open(ScreenshotRequest r){ThreadCheck();Opens++;return new Session(this);}
    }
    static void Pump(Task task){var end=DateTime.UtcNow.AddSeconds(20);while(!task.IsCompleted&&DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(3);}if(!task.IsCompleted)throw new Exception("Timeout");task.GetAwaiter().GetResult();}
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action test){try{test();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"screenshot-speed-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        ScreenshotRequest Request(string api="WindowsGraphicsCapture")=>new(new Rectangle(10,20,16,16),IntPtr.Zero,api,false,directory,"PNG",90,444,ProcessingMode:"Speed");
        Check("Same speed target reuses session, reads new image, stays on one MTA thread and closes there",()=>
        {
            var backend=new Backend();using(var worker=new ScreenshotCaptureWorker(backend))
            {var a=worker.ReadAsync(Request()).GetAwaiter().GetResult();backend.Value=2;var b=worker.ReadAsync(Request()).GetAwaiter().GetResult();if(a[0]!=1||b[0]!=2||backend.Opens!=1||backend.Closes!=0)throw new Exception("Reuse/freshness");}
            if(backend.Closes!=1||backend.Threads.Distinct().Count()!=1)throw new Exception("Thread ownership/release");
        });
        Check("Normal always uses original path; switching to normal releases retained session",()=>
        {
            var backend=new Backend();using var worker=new ScreenshotCaptureWorker(backend);worker.ReadAsync(Request()).GetAwaiter().GetResult();
            for(int i=0;i<2;i++)if(worker.ReadAsync(Request() with{ProcessingMode="Normal"}).GetAwaiter().GetResult()[0]!=99)throw new Exception("Normal output");
            if(backend.Normals!=2||backend.Closes!=1||backend.Opens!=1)throw new Exception("Normal changed");
        });
        Check("Recording desktop screenshot bypasses DXGI in normal/speed, releases retained session, then resumes",()=>
        {
            foreach(string mode in new[]{"Normal","Speed"})
            {
                var backend=new Backend();using var worker=new ScreenshotCaptureWorker(backend);var r=Request("DesktopDuplication");worker.ReadAsync(r).GetAwaiter().GetResult();
                var pixels=worker.ReadAsync(r with{ProcessingMode=mode},desktopSnapshot:true).GetAwaiter().GetResult();
                if(pixels[0]!=88||backend.Screens!=1||backend.Closes!=1||backend.Opens!=1||backend.Normals!=0)throw new Exception("Recording path "+mode);
                worker.ReadAsync(r).GetAwaiter().GetResult();if(backend.Opens!=2)throw new Exception("Idle capture not restored");
            }
        });
        Check("Recording flag preserves WGC and HWND routing; session release is acknowledged",()=>
        {
            var backend=new Backend();using var worker=new ScreenshotCaptureWorker(backend);worker.ReleaseSession();
            worker.ReadAsync(Request(),desktopSnapshot:true).GetAwaiter().GetResult();if(backend.Opens!=1||backend.Screens!=0)throw new Exception("WGC replaced");
            worker.ReleaseSession();if(backend.Closes!=1)throw new Exception("Release returned before closing");
            backend.Direct=true;var p=worker.ReadAsync(Request("DesktopDuplication") with{Window=(IntPtr)123},desktopSnapshot:true).GetAwaiter().GetResult();if(p[0]!=66||backend.Screens!=0)throw new Exception("HWND replaced");
        });
        Check("Region, API, cursor, HWND/process changes invalidate reuse",()=>
        {
            var backend=new Backend();using var worker=new ScreenshotCaptureWorker(backend);var r=Request();worker.ReadAsync(r).GetAwaiter().GetResult();
            foreach(var next in new[]{r with{Area=new Rectangle(11,20,16,16)},r with{CaptureApi="DesktopDuplication"},r with{Cursor=true},r with{Window=(IntPtr)123,WindowProcessId=42}})worker.ReadAsync(next).GetAwaiter().GetResult();
            if(backend.Opens!=5||backend.Closes!=4)throw new Exception("Target key incomplete");
        });
        Check("Desktop no-frame wait switches to current GDI image with short native polls",()=>
        {
            var backend=new Backend{Empty=true};using var worker=new ScreenshotCaptureWorker(backend);var watch=Stopwatch.StartNew();
            var pixels=worker.ReadAsync(Request("DesktopDuplication")).GetAwaiter().GetResult();
            if(pixels[0]!=88||backend.Screens!=1||backend.Normals!=0||backend.Waits.Any(x=>x!=5))throw new Exception("Fallback/waits");
            File.WriteAllText(Path.Combine(directory,"desktop-wait.json"),JsonSerializer.Serialize(new{elapsedMs=watch.Elapsed.TotalMilliseconds,nativeWaitMs=5,targetBudgetMs=80}));
            backend.Empty=false;backend.Value=3;if(worker.ReadAsync(Request("DesktopDuplication")).GetAwaiter().GetResult()[0]!=3||backend.Opens!=1)throw new Exception("Session not reusable after GDI fallback");
        });
        Check("WGC without a fresh frame recreates through normal; never returns cached screenshot",()=>
        {
            var backend=new Backend();using var worker=new ScreenshotCaptureWorker(backend);worker.ReadAsync(Request()).GetAwaiter().GetResult();backend.Empty=true;
            if(worker.ReadAsync(Request()).GetAwaiter().GetResult()[0]!=99||backend.Closes!=1||backend.Normals!=1||backend.Screens!=0)throw new Exception("Stale frame or wrong target fallback");
        });
        Check("Lost session recreates once; repeated failure uses normal; unrecoverable error reported",()=>
        {
            var backend=new Backend{Failures=1};using var worker=new ScreenshotCaptureWorker(backend);worker.ReadAsync(Request()).GetAwaiter().GetResult();if(backend.Opens!=2||backend.Normals!=0)throw new Exception("Retry");
            backend.Failures=2;if(worker.ReadAsync(Request()).GetAwaiter().GetResult()[0]!=99||backend.Normals!=1)throw new Exception("Normal fallback");
            backend.Failures=2;backend.NormalFails=true;try{worker.ReadAsync(Request()).GetAwaiter().GetResult();throw new Exception("Error swallowed");}catch(IOException e)when(e.Message=="Normal failed"){}
        });
        Check("Display/power invalidation and idle cleanup recreate safely",()=>
        {
            var backend=new Backend();using var worker=new ScreenshotCaptureWorker(backend,idleMs:50);worker.ReadAsync(Request()).GetAwaiter().GetResult();worker.Invalidate();worker.ReadAsync(Request()).GetAwaiter().GetResult();if(backend.Opens!=2)throw new Exception("Generation");
            var end=DateTime.UtcNow.AddSeconds(3);while(Volatile.Read(ref backend.Closes)<2&&DateTime.UtcNow<end)Thread.Sleep(10);if(backend.Closes!=2)throw new Exception("Idle leak");worker.ReadAsync(Request()).GetAwaiter().GetResult();if(backend.Opens!=3)throw new Exception("Idle reopen");
        });
        Check("Invalidation during frame acquisition discards obsolete result",()=>
        {
            using var entered=new ManualResetEventSlim();using var release=new ManualResetEventSlim();var backend=new Backend{Entered=entered,Release=release,Value=2};using var worker=new ScreenshotCaptureWorker(backend);
            var task=worker.ReadAsync(Request());try{if(!entered.Wait(5000))throw new Exception("No read");worker.Invalidate();}finally{release.Set();}
            if(task.GetAwaiter().GetResult()[0]!=2||backend.Opens!=2)throw new Exception("Obsolete frame escaped");
        });
        Check("Direct HWND image path retained; old cached session released",()=>
        {
            var backend=new Backend();using var worker=new ScreenshotCaptureWorker(backend);worker.ReadAsync(Request()).GetAwaiter().GetResult();backend.Direct=true;
            if(worker.ReadAsync(Request() with{Window=(IntPtr)123}).GetAwaiter().GetResult()[0]!=66||backend.Closes!=1||backend.Opens!=1)throw new Exception("Direct window path");
        });
        Check("Native DLL contains old and fast exports",()=>
        {
            var native=NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory,"FreedomSnapRec.Capture.dll"));try{foreach(var name in new[]{"rr_open","rr_read","rr_read_screenshot","rr_read_screenshot_fast","rr_snapshot_window","rr_save_image"})if(NativeLibrary.GetExport(native,name)==IntPtr.Zero)throw new Exception(name);}finally{NativeLibrary.Free(native);}
        });
        Check("Actual HWND pixels update in normal and speed modes without wrong monitor substitution",()=>
        {
            using var target=new Form{FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Location=Screen.PrimaryScreen!.Bounds.Location+new Size(80,90),ClientSize=new Size(127,65),BackColor=Color.FromArgb(150,60,20)};target.Show();target.Refresh();Application.DoEvents();
            WindowCapture.TryBounds(target.Handle,out var bounds);using var worker=new ScreenshotCaptureWorker();
            foreach(var mode in new[]{"Normal","Speed","Speed"})
            {
                target.BackColor=mode=="Normal"?Color.FromArgb(150,60,20):Color.FromArgb(30,90,180);target.Refresh();Application.DoEvents();
                var r=new ScreenshotRequest(bounds,target.Handle,"WindowsGraphicsCapture",false,directory,"PNG",90,444,Environment.ProcessId,ProcessingMode:mode);var task=worker.ReadAsync(r);Pump(task);var pixels=task.Result;int center=(32*127+63)*4;var c=target.BackColor;
                if(pixels[center]!=c.B||pixels[center+1]!=c.G||pixels[center+2]!=c.R)throw new Exception($"Pixels {mode}: BGR={pixels[center]},{pixels[center+1]},{pixels[center+2]} expected {c}");
            }
            target.Close();
        });
        Check("Main recording screenshots: real GDI pixels saved as lossless PNG and JPG in both processing modes",()=>
        {
            const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            foreach(var mode in new[]{"Normal","Speed"})
            {
                var folder=Path.Combine(directory,"during-recording-"+mode);
                var bounds=new Rectangle(Screen.PrimaryScreen!.Bounds.Location+new Size(100,100),new Size(127,65));
                var settings=new Settings(Path.Combine(directory,"recording-"+mode+".ini")){Area=bounds,RectangleArea=bounds,CaptureApi="DesktopDuplication",CaptureTarget="Rectangle",ScreenshotProcessingMode=mode,OutputFolder=folder,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",ActiveWindowScreenshotKey="",Cursor=false};
                using var form=new MainForm(settings,preview:true);form.Show();
                ((AreaForm)typeof(MainForm).GetField("area",flags)!.GetValue(form)!).Hide();
                using var fixture=new Form{FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Bounds=bounds,TopMost=true,BackColor=Color.FromArgb(30,90,180)};fixture.Show();fixture.Refresh();Application.DoEvents();
                using var recording=new RecordingSession(settings);typeof(MainForm).GetField("session",flags)!.SetValue(form,recording);typeof(RecordingSession).GetProperty("Active")!.SetValue(recording,true);
                try
                {
                    foreach(var format in new[]{"PNG","JPG"})
                    {
                        settings.ScreenshotFormat=format;settings.ScreenshotQuality=100;
                        typeof(MainForm).GetMethod("RequestScreenshot",flags)!.Invoke(form,null);Pump(form.ScreenshotTask!);
                        if(!Directory.Exists(folder))throw new Exception("No output folder: "+((Label)typeof(MainForm).GetField("status",flags)!.GetValue(form)!).Text);
                        var files=Directory.GetFiles(folder,"*."+format.ToLowerInvariant());if(files.Length!=1)throw new Exception("No saved image "+mode+format);
                        using var image=new Bitmap(files[0]);if(image.Size!=bounds.Size)throw new Exception("Wrong dimensions");
                        for(int y=2;y<image.Height-2;y++)for(int x=2;x<image.Width-2;x++)
                        {
                            var c=image.GetPixel(x,y);var expected=fixture.BackColor;int tolerance=format=="PNG"?0:3;
                            if(Math.Abs(c.R-expected.R)>tolerance||Math.Abs(c.G-expected.G)>tolerance||Math.Abs(c.B-expected.B)>tolerance)throw new Exception($"Pixel mismatch {mode} {format} {x},{y}: {c}");
                        }
                    }
                }
                finally{typeof(RecordingSession).GetProperty("Active")!.SetValue(recording,false);fixture.Close();form.Close();}
            }
        });
        Check("Settings default normal / legacy INI / explicit choices persist",()=>
        {
            var path=Path.Combine(directory,"settings.ini");File.WriteAllText(path,"[Recorder]\nQuality=80\n");var settings=new Settings(path);if(settings.ScreenshotProcessingMode!="Normal")throw new Exception("Default");
            foreach(var mode in new[]{"Speed","Normal"}){settings.ScreenshotProcessingMode=mode;settings.Save();if(new Settings(path).ScreenshotProcessingMode!=mode)throw new Exception("Persistence");}
            settings.ScreenshotProcessingMode="invalid";settings.Save();if(new Settings(path).ScreenshotProcessingMode!="Normal")throw new Exception("Invalid default");

        });
        using(var fixture=new Form{FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Location=Screen.PrimaryScreen!.Bounds.Location+new Size(100,100),ClientSize=new Size(127,65),BackColor=Color.FromArgb(30,90,180)})
        {
            fixture.Show();fixture.Refresh();Application.DoEvents();WindowCapture.TryBounds(fixture.Handle,out var bounds);var diagnostic=new List<object>();
            foreach(string api in new[]{"DesktopDuplication","WindowsGraphicsCapture"})
            {
                var request=new ScreenshotRequest(bounds,api=="WindowsGraphicsCapture"?fixture.Handle:IntPtr.Zero,api,false,directory,"PNG",90,444,Environment.ProcessId,ProcessingMode:"Speed");
                var done=new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
                var thread=new Thread(()=>
                {
                    try
                    {
                        var backend=new ScreenshotService.NativeBackend();long cutoff=(long)(Stopwatch.GetTimestamp()*(10000000.0/Stopwatch.Frequency));using var session=backend.Open(request);var pixels=new byte[127*65*4];var watch=Stopwatch.StartNew();int status=0;
                        while(watch.ElapsedMilliseconds<1500){status=session.Read(pixels,api=="DesktopDuplication"?5:0,cutoff);if(status!=0)break;Thread.Sleep(5);}
                        if(status<0)throw new IOException("Native fast read HRESULT 0x"+status.ToString("X8"));
                        int offset=(32*127+63)*4;done.SetResult(new{api,available=status>0,centerB=pixels[offset],centerG=pixels[offset+1],centerR=pixels[offset+2],waitMs=watch.Elapsed.TotalMilliseconds});
                    }
                    catch(Exception e){done.SetResult(new{api,available=false,error=e.Message});}
                }){IsBackground=true};thread.SetApartmentState(ApartmentState.MTA);thread.Start();Pump(done.Task);diagnostic.Add(done.Task.Result);thread.Join();
            }
            File.WriteAllText(Path.Combine(directory,"native-fast-diagnostics.json"),JsonSerializer.Serialize(diagnostic,new JsonSerializerOptions{WriteIndented=true}));fixture.Close();
        }
        foreach(var language in new[]{"ko-KR","en-US"})Check(language+": screenshot setting, save/cancel, quality and retained-session help",()=>
        {
            L.Load(language);var settings=new Settings(Path.Combine(directory,language+".ini")){Language=language,OutputFolder=directory};using(var dialog=new EncoderSettingsForm(settings))
            {dialog.Show();dialog.Tabs.SelectedIndex=1;Application.DoEvents();if(!dialog.ScreenshotNormal.Checked||dialog.ScreenshotSpeed.Checked)throw new Exception("Default");
            var row=dialog.ScreenshotNormal.Parent!.Parent!;if(dialog.Pages[1].Controls.GetChildIndex(row)!=dialog.Pages[1].Controls.Count-2)throw new Exception("Not last row");
            if(dialog.ScreenshotNormal.Appearance!=Appearance.Button||dialog.ScreenshotSpeed.Appearance!=Appearance.Button)throw new Exception("Button style");
            dialog.Pages[1].ScrollControlIntoView(row);Application.DoEvents();if(!dialog.ScreenshotNormal.Visible||!dialog.ScreenshotSpeed.Visible)throw new Exception("Visibility");
            dialog.ScreenshotSpeed.PerformClick();if(dialog.ScreenshotNormal.Checked||!dialog.ScreenshotSpeed.Checked)throw new Exception("Exclusive selection");
            if(dialog.ScreenshotNormal.Bounds.IntersectsWith(dialog.ScreenshotSpeed.Bounds))throw new Exception("Overlap");
            using var bmp=new Bitmap(dialog.Width,dialog.Height);dialog.DrawToBitmap(bmp,new Rectangle(Point.Empty,dialog.Size));bmp.Save(Path.Combine(directory,language+".png"));dialog.SaveValues();}
            if(new Settings(settings.ConfigPath).ScreenshotProcessingMode!="Speed")throw new Exception("Save");using(var dialog=new EncoderSettingsForm(settings)){if(!dialog.ScreenshotSpeed.Checked)throw new Exception("Restore");dialog.ScreenshotNormal.PerformClick();dialog.Close();}if(settings.ScreenshotProcessingMode!="Speed")throw new Exception("Cancel");
            using var help=new HelpService();string text=help.Read("screenshot_processing","");if(!text.Contains("80ms")||!text.Contains("150ms")||!text.Contains(language=="ko-KR"?"30초":language=="en-US"?"30 idle":"30秒"))throw new Exception("Help");using var rendered=HelpService.CreateHelpText(text);if(rendered.Text.Contains("**"))throw new Exception("Markdown");
        });
    }
}
