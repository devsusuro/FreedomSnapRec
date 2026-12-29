using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class WebcamLivePreviewTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    [DllImport("user32.dll",SetLastError=true)]static extern bool GetWindowDisplayAffinity(IntPtr hwnd,out uint affinity);
    internal static void RenderLayout(string root)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");using var form=new EncoderSettingsForm(new Settings(Path.Combine(root,"layout.ini")));
        typeof(EncoderSettingsForm).GetField("webcamLoaded",Flags)!.SetValue(form,true);form.Show();form.Tabs.SelectedIndex=2;Application.DoEvents();
        using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(root,"webcam-layout.png"));}
        form.Tabs.SelectedTab=form.Tabs.TabPages.Cast<TabPage>().Single(p=>p.Name=="appearanceTab");Application.DoEvents();
        using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(root,"appearance-layout.png"));}form.Close();
    }
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);var results=new List<object>();
        void Pump(Task task){var until=DateTime.UtcNow.AddSeconds(90);while(!task.IsCompleted&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}if(!task.IsCompleted)throw new TimeoutException("Preview test timeout");task.GetAwaiter().GetResult();}
        async Task Check(string name,Func<Task> action){try{L.Load("ko-KR");await action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"webcam-live-preview-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name){var dir=Path.Combine(root,name);Directory.CreateDirectory(dir);return new Settings(Path.Combine(dir,"test.ini")){OutputFolder=dir,Area=new Rectangle(80,80,160,120),Webcam=true,WebcamSaveMode="Overlay",WebcamShowPreview=true,WebcamSize=50,WebcamHeightSize=50,EncodingMode="Direct",DirectEncoder="CPU",Codec="H264",Container="mp4",Mode="화면만",SystemAudio=false,Microphone=false,Fps=30,FixedFps=true,KeyframeInterval=0,RecordingDateFormat="None",RecordingPrefix="shared"};}
        AudioCaptureSession Audio(Settings s,string prefix)=>new(s,prefix,Array.Empty<WaveFormat>());
        async Task Show(WebcamLivePreview live,Settings s,bool recording=false)
        {
            var until=DateTime.UtcNow.AddSeconds(10);while(DateTime.UtcNow<until){live.Update(s,s.Area,recording,true);if(live.Window?.Visible==true)return;await Task.Delay(30);}throw new Exception("Preview not shown");
        }
        foreach(bool actual in new[]{false,true})Pump(Check((actual?"Actual":"Synthetic")+" camera shared by overlay preview and recorder / hide keeps recording",async()=>
        {
            var s=Config(actual?"actual":"synthetic");int opened=0;using var live=new WebcamLivePreview{SourceFactory=value=>{Interlocked.Increment(ref opened);return actual?new WebcamRawFrames(value):new Camera();}};
            await Show(live,s);if(!live.Window!.Overlay||!live.Window.TopMost)throw new Exception("Overlay style");var expected=WebcamOverlayRecording.Bounds(s,actual?new Size(1920,1080):new Size(64,48));
            if(!actual&&live.Window.Bounds!=new Rectangle(s.Area.X+expected.X,s.Area.Y+expected.Y,expected.Width,expected.Height))throw new Exception("Overlay location");
            using var session=new DirectRecordingSession(s,()=>new ScreenFrames(),Audio,live.Acquire);var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();await Task.Delay(300);
            live.Update(s,s.Area,true,false);int before=session.Frames;await Task.Delay(300);if(live.Window.Visible||!session.Active||session.Frames<=before)throw new Exception("Hiding stopped recording");await Show(live,s,true);if(opened!=1)throw new Exception("Camera opened more than once: "+opened);
            using(var bitmap=new Bitmap(live.Window.Width,live.Window.Height)){live.Window.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));bitmap.Save(Path.Combine(s.OutputFolder,"preview.png"));}
            await Task.Delay(300);session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(30));if(!result.Item1)throw new Exception(result.Item2);
            string file=Directory.GetFiles(s.OutputFolder,"*.mp4").Single();var decode=await RecordingSession.RunFfmpeg(["-v","error","-i",file,"-f","null","-"],20);if(decode.Code!=0)throw new Exception(decode.Log);if(opened!=1)throw new Exception("Preview reopened input while recording");
        }));
        Pump(Check("Separate and webcam-only preview windows / shared camera / user close hides only",async()=>
        {
            var s=Config("separate");s.WebcamSaveMode="Separate";int opened=0;using var live=new WebcamLivePreview{SourceFactory=_=>{opened++;return new Camera();}};bool hidden=false;live.HiddenByUser=()=>hidden=true;
            await Show(live,s);if(live.Window!.Overlay||live.Window.FormBorderStyle!=FormBorderStyle.SizableToolWindow)throw new Exception("Separate preview not independently resizable");live.Window.Close();if(!hidden||live.Window.Visible||live.Window.IsDisposed)throw new Exception("Close did not preserve preview");
            s.CaptureTarget="Webcam";await Show(live,s);using var session=new WebcamOnlySession(s,live.Acquire,Audio);var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,_)=>done.TrySetResult(ok);session.Start();await Task.Delay(350);live.Update(s,s.Area,true,false);await Task.Delay(200);if(!session.Active)throw new Exception("Camera-only recording stopped on hide");session.Stop();if(!await done.Task.WaitAsync(TimeSpan.FromSeconds(30))||opened!=1)throw new Exception("Camera-only preview/input sharing");
        }));
        Pump(Check("Separate screen and camera recording share the preview input",async()=>
        {
            var s=Config("separate-recording");s.WebcamSaveMode="Separate";int opened=0;using var live=new WebcamLivePreview{SourceFactory=_=>{opened++;return new Camera();}};await Show(live,s);
            using var session=new DirectRecordingSession(s,()=>new ScreenFrames(),Audio,live.Acquire);var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,_)=>done.TrySetResult(ok);session.Start();live.Update(s,s.Area,true,false);await Task.Delay(500);session.TogglePause();await Task.Delay(150);session.TogglePause();await Task.Delay(450);session.Stop();if(!await done.Task.WaitAsync(TimeSpan.FromSeconds(30))||opened!=1||Directory.GetFiles(s.OutputFolder,"*.mp4").Length!=2)throw new Exception("Separate input or output regression");
        }));
        Pump(Check("New shortcut assignments resolve preview key collisions",()=>
        {
            var s=Config("key-collision");s.WebcamPreviewKey="Ctrl+Tab";using var main=new MainForm(s,preview:true);main.ShortcutNotice=_=>{};main.CommitShortcut("StartKey","Ctrl+Tab");if(s.WebcamPreviewKey!="Ctrl+Tab"||s.StartKey=="Ctrl+Tab")throw new Exception("Existing preview key was overwritten");s.StartKey="Ctrl+Alt+F12";var draft=EncoderSettingsForm.ResolveShortcutDraft(s,new Dictionary<string,string>{{"WebcamPreviewKey",s.StartKey}});if(draft.Values["WebcamPreviewKey"]!="Ctrl+Tab"||!draft.Conflicts.Contains("StartKey"))throw new Exception("Existing main key was overwritten");return Task.CompletedTask;
        }));
        Pump(Check("Idle hide releases camera / reconfigure never overlaps devices / suspend releases",async()=>
        {
            var s=Config("release");int active=0,peak=0;using var live=new WebcamLivePreview{SourceFactory=_=>{int now=Interlocked.Increment(ref active);peak=Math.Max(peak,now);return new Camera(()=>Interlocked.Decrement(ref active));}};
            await Show(live,s);s.WebcamSize=75;await Show(live,s);live.Update(s,s.Area,false,false);live.Suspend();if(active!=0||peak!=1)throw new Exception("Camera process overlap/leak");
            await Show(live,s);live.Suspend();if(active!=0)throw new Exception("Settings suspend kept device open");
        }));
        foreach(string mode in new[]{"late-failure","observed-removal","retry-fails"})Pump(Check("Main webcam reconnect and error details: "+mode,async()=>
        {
            var s=Config("main-"+mode);
            using var main=new MainForm(s,preview:true);
            bool present=true;main.WebcamProbe=()=>present;
            main.DetectWebcam();main.Show();
            var live=(WebcamLivePreview)typeof(MainForm).GetField("webcamLive",Flags)!.GetValue(main)!;
            var status=(Label)typeof(MainForm).GetField("status",Flags)!.GetValue(main)!;
            var refresh=typeof(MainForm).GetMethod("RefreshWebcamLivePreview",Flags)!;
            int opened=0,drop=0;
            string failure="Camera disconnected: "+new string('x',300)+" full driver error";
            live.SourceFactory=_=>
            {
                int attempt=Interlocked.Increment(ref opened);
                if(attempt==2&&mode=="retry-fails")throw new IOException(failure);
                return new Camera(readError:()=>attempt==1&&Volatile.Read(ref drop)!=0?new IOException(failure):null);
            };
            async Task WaitUntil(Func<bool> ready)
            {
                var until=Stopwatch.StartNew();
                while(!ready())
                {
                    if(until.Elapsed>TimeSpan.FromSeconds(8))throw new TimeoutException(mode);
                    refresh.Invoke(main,null);await Task.Delay(20);
                }
            }
            await WaitUntil(()=>live.Window?.Visible==true);
            if(mode=="observed-removal")
            {
                present=false;main.DetectWebcam();
                if(s.Webcam||live.Window!.Visible)throw new Exception("Removed webcam remained active");
                present=true;main.DetectWebcam();
                if(!s.Webcam)throw new Exception("Webcam selection was lost");
            }
            else
            {
                main.DetectWebcam();await Task.Delay(500);
                Volatile.Write(ref drop,1);
                await WaitUntil(()=>status.Cursor==Cursors.Hand);
                if(main.OwnedForms.OfType<NotificationForm>().Any())throw new Exception("Warning opened without clicking");
                typeof(Control).GetMethod("OnClick",Flags)!.Invoke(status,[EventArgs.Empty]);
                using var notification=main.OwnedForms.OfType<NotificationForm>().Single();
                if(!notification.Details.Text.Contains(failure))throw new Exception("Full driver error missing");
                notification.Close();
            }
            await WaitUntil(()=>Volatile.Read(ref opened)==2&&(mode=="retry-fails"||live.Window?.Visible==true));
            for(int i=0;i<15;i++){refresh.Invoke(main,null);await Task.Delay(30);}
            if(opened!=2||mode=="retry-fails"&&live.Window?.Visible==true)throw new Exception("Retry did not stay bounded");
            main.Close();
        }));
        Pump(Check("Bounded recording subscription fails visibly when consumer stalls",async()=>
        {
            var s=Config("bounded");await using var hub=new WebcamFrameHub(s,_=>new Camera());using var lease=hub.Subscribe();await lease.Read(new byte[64*48*4],CancellationToken.None);await Task.Delay(750);bool failed=false;try{await lease.Read(new byte[64*48*4],CancellationToken.None);}catch(IOException){failed=true;}if(!failed)throw new Exception("Slow subscriber silently dropped frames");
        }));
        Pump(Check("Capture affinity and no-activation styles protect both preview modes",()=>
        {
            foreach(bool overlay in new[]{false,true}){using var window=new WebcamPreviewWindow(overlay);_=window.Handle;if(!Native.SetWindowDisplayAffinity(window.Handle,0x11)||!GetWindowDisplayAffinity(window.Handle,out var mode)||mode!=0x11)throw new Exception("Capture exclusion unavailable");}
            return Task.CompletedTask;
        }));
        Pump(Check("Exclusion failure prevents preview display",async()=>
        {
            var s=Config("exclude-failure");using var live=new WebcamLivePreview{SourceFactory=_=>new Camera(),ExcludeCapture=_=>false};bool blocked=false;try{await Show(live,s);}catch(System.ComponentModel.Win32Exception){blocked=true;}if(!blocked||live.Window?.Visible==true)throw new Exception("Unprotected preview displayed");
        }));
        foreach(bool shared in new[]{false,true})Pump(Check((shared?"Shared":"Separate")+" Ctrl+Tab registration and preview visibility",async()=>
        {
            var s=Config(shared?"hotkey-shared":"hotkey-separate");
            s.WebcamPreviewKey="Ctrl+Tab";s.MousePreviewKey=shared?"Ctrl+Tab":"Ctrl+Alt+Shift+F17";
            s.TextOverlayShowPreview=s.MouseShowEffects=true;
            using var main=new MainForm(s,preview:true);main.Show();var live=(WebcamLivePreview)typeof(MainForm).GetField("webcamLive",Flags)!.GetValue(main)!;live.SourceFactory=_=>new Camera();
            var refresh=typeof(MainForm).GetMethod("RefreshWebcamLivePreview",Flags)!;var until=DateTime.UtcNow.AddSeconds(5);while(live.Window?.Visible!=true&&DateTime.UtcNow<until){refresh.Invoke(main,null);await Task.Delay(30);}if(live.Window?.Visible!=true)throw new Exception("Main preview missing");
            var bindings=new List<(int Id,uint Mod,uint Key)>();
            main.RegisterHotkey=(_,id,mod,key)=>{bindings.Add((id,mod,key));return true;};
            s.AllowOverlappingHotkeys=false;
            var preview=typeof(MainForm).GetField("preview",Flags)!;
            preview.SetValue(main,false);
            try{typeof(MainForm).GetMethod("RegisterKeys",Flags)!.Invoke(main,null);}
            finally{preview.SetValue(main,true);}
            var tabBindings=bindings.Where(binding=>(binding.Mod&0xf)==2&&binding.Key==(uint)Keys.Tab).ToArray();
            if(tabBindings.Length!=1||!shared&&tabBindings[0].Id!=19||
                shared&&bindings.Any(binding=>binding.Id is 19 or 20)||
                !shared&&!bindings.Any(binding=>binding.Id==20&&(binding.Mod&0xf)==7&&binding.Key==(uint)Keys.F17))
                throw new Exception("Incorrect webcam and mouse preview registrations");
            var dispatch=typeof(MainForm).GetMethod("WndProc",Flags)!;
            void Press()=>dispatch.Invoke(main,[Message.Create(main.Handle,0x312,(IntPtr)tabBindings[0].Id,IntPtr.Zero)]);
            Press();
            if(s.WebcamShowPreview||s.TextOverlayShowPreview||s.MouseShowEffects==shared||live.Window.Visible)
                throw new Exception("Hotkey did not hide the expected previews");
            Press();
            if(!s.WebcamShowPreview||!s.TextOverlayShowPreview||!s.MouseShowEffects)
                throw new Exception("Hotkey did not restore the expected preferences");
            main.Close();
        }));
        Pump(Check("Closing the separate webcam preview enables saving the display preference",async()=>
        {
            var s=Config("close-and-save");s.WebcamSaveMode="Separate";
            using var main=new MainForm(s,preview:true);main.Show();
            var live=(WebcamLivePreview)typeof(MainForm).GetField("webcamLive",Flags)!.GetValue(main)!;
            live.SourceFactory=_=>new Camera();
            await Show(live,s);
            typeof(MainForm).GetMethod("SaveProfileForExit",Flags)!.Invoke(main,null);
            var save=(Button)typeof(MainForm).GetField("saveButton",Flags)!.GetValue(main)!;
            if(save.Enabled||!new Settings(s.ConfigPath).WebcamShowPreview||live.Window!.Overlay)
                throw new Exception("Separate preview did not start from a saved ON preference");
            live.Window.Close();
            if(s.WebcamShowPreview||live.Window.Visible||!save.Enabled||!new Settings(s.ConfigPath).WebcamShowPreview)
                throw new Exception("Closing the preview did not enable saving");
            save.PerformClick();
            if(save.Enabled||new Settings(s.ConfigPath).WebcamShowPreview)throw new Exception("Preview OFF was not saved");
            main.Close();
        }));
        Pump(Check("Crop guide alternates every 500ms without changing effect selection",async()=>
        {
            using var image=new Bitmap(320,240);var selection=new RectangleF(.1f,.1f,.2f,.2f);using var form=new WebcamEffectRegionForm(image,selection,new RectangleF(.25f,.25f,.5f,.5f));form.Show();if(form.CropGuideColor!=Color.DeepSkyBlue)throw new Exception("First guide color");await Task.Delay(550);if(form.CropGuideColor!=Color.Yellow)throw new Exception("500ms guide color");await Task.Delay(520);if(form.CropGuideColor!=Color.DeepSkyBlue||form.RegionSelection!=selection)throw new Exception("Guide changed selection");
            using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));bitmap.Save(Path.Combine(root,"crop-guide.png"));form.Close();
        }));
        Pump(Check("Theme selector, localized preview shortcut and crop controls",()=>
        {
            using var settings=new EncoderSettingsForm(Config("settings"));
            var tab=settings.Tabs.TabPages.Cast<TabPage>().Single(p=>p.Name=="appearanceTab");
            if(tab.Text!="색,테마"||!tab.Contains(settings.ThemeChoice)||settings.ThemeChoice.Items.Count==0)
                throw new Exception("Theme selector is missing");
            var caption=settings.WebcamPreviewKey.Parent!.Controls.OfType<Label>().Single(label=>label.Text.EndsWith(L.T("webcam.previewKey"),StringComparison.Ordinal));
            var crop=settings.Controls.Find("webcamCropArea",true).OfType<Button>().Single();
            if(caption.Text!="└ "+L.T("webcam.previewKey")||crop.Text!=L.T("webcam.chooseCropAreaButton")||!crop.Enabled)
                throw new Exception("Incorrect shortcut label or crop command");
            return Task.CompletedTask;
        }));
    }
    sealed class ScreenFrames:DirectRecordingSession.IFrameSource{public int Read(byte[] pixels){Array.Fill(pixels,(byte)20);return 1;}public void MoveTo(Point p){}public void Dispose(){}}
    sealed class Camera(Action? disposed=null,Func<Exception?>? readError=null):IWebcamFrames,IWebcamAutomaticFormat
    {
        public WebcamAutomaticFormat? AutomaticFormat{get;init;}
        int frame,closed;public int Width=>64;public int Height=>48;public int Fps=>30;
        public async Task Read(byte[] pixels,CancellationToken token){await Task.Delay(30,token).ConfigureAwait(false);if(readError?.Invoke() is {} error)throw error;frame++;for(int i=0;i<pixels.Length;i+=4){pixels[i]=(byte)(frame%100);pixels[i+1]=180;pixels[i+2]=40;pixels[i+3]=0;}}
        public void Dispose(){if(Interlocked.Exchange(ref closed,1)==0)disposed?.Invoke();}
    }
}
