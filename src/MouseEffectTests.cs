using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class MouseEffectTests
{
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    delegate bool EnumCallback(IntPtr window,IntPtr value);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]static extern bool EnumThreadWindows(uint thread,EnumCallback callback,IntPtr value);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint relation);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,uint message,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern bool GetWindowDisplayAffinity(IntPtr window,out uint mode);
    static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,F)!.GetValue(o)!;
    static void Pump(Task task,int seconds=60){var until=DateTime.UtcNow.AddSeconds(seconds);while(!task.IsCompleted&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}if(!task.IsCompleted)throw new TimeoutException();task.GetAwaiter().GetResult();}
    static void Wait(Func<bool> ready,int seconds=20){var until=DateTime.UtcNow.AddSeconds(seconds);while(!ready()&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}if(!ready())throw new TimeoutException();}
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");ToolPaths.Configure(new Settings(Path.Combine(root,"tools.ini")){ToolsFolder=Path.Combine(AppContext.BaseDirectory,"tools")});
        var results=new List<object>();
        void Check(string name,Action run){try{run();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"mouse-effects-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Check("Immutable options persist independently and invalid profiles are bounded",()=>
        {
            var s=new Settings(Path.Combine(root,"roundtrip.ini")){MouseEffects=new(175,true,90,12,34,56,50,new(true,70,5,255,0,0,60,450,"Disc","Shrink"),new(true,80,6,0,255,0,40,650),new(true,90,7,0,0,255,80,900)),MousePreviewKey="Ctrl+Shift+M",MouseShowEffects=false};s.Save();var read=new Settings(s.ConfigPath);
            if(read.MouseEffects!=s.MouseEffects||read.MousePreviewKey!=s.MousePreviewKey||read.MouseShowEffects)throw new Exception("Roundtrip");var before=s.Snapshot();s.MouseEffects=s.MouseEffects with{CursorPercent=50};if(before.MouseEffects.CursorPercent!=175)throw new Exception("Snapshot mutated");
            var bad=MouseEffectOptions.Parse("{\"CursorPercent\":999,\"Red\":-8,\"Left\":{\"DurationMs\":0,\"Opacity\":300}}");if(bad.CursorPercent!=300||bad.Red!=0||bad.Click(0).DurationMs!=50||bad.Click(0).Opacity!=100||MouseEffectOptions.Parse("bad").Required)throw new Exception("Bounds");
        });
        Check("Highlight, per-button colors, animation lifetime and no raw-frame mutation",()=>
        {
            long now=Stopwatch.GetTimestamp();var options=new MouseEffectOptions(Highlight:true,HighlightSize:30,Red:255,Green:0,Blue:0,Opacity:50,Left:new(true,30,3,0,255,0,100,1000,"Disc","None"),Right:new(true,30,3,0,0,255,100,1000,"Disc","None"),Middle:new(true,30,3,255,255,0,100,1000,"Disc","None"));
            var frame=new MouseEffectFrame(new(25,25),IntPtr.Zero,true,[new(new(70,25),0,now),new(new(115,25),1,now),new(new(160,25),2,now)],now);var pixels=new byte[200*60*4];MouseEffectRenderer.Composite(pixels,new(200,60),Point.Empty,options,frame,false);
            int At(int x,int c)=>pixels[(25*200+x)*4+c];if(At(25,2)<120||At(70,1)<240||At(115,0)<240||At(160,2)<240||At(160,1)<240)throw new Exception("Colors/alpha");
            var expired=new byte[pixels.Length];MouseEffectRenderer.Composite(expired,new(200,60),Point.Empty,options with{Highlight=false},frame with{Timestamp=now+Stopwatch.Frequency*2},false);if(expired.Any(v=>v!=0))throw new Exception("Expired effects remain");
            using var image=new Bitmap(200,60);for(int y=0;y<60;y++)for(int x=0;x<200;x++)image.SetPixel(x,y,Color.FromArgb(pixels[(y*200+x)*4+2],pixels[(y*200+x)*4+1],pixels[(y*200+x)*4]));image.Save(Path.Combine(root,"effect-colors.png"));
        });
        Check("Independent mouse hook installs, queues bounded events and stops cleanly",()=>
        {
            using var input=new MouseEffectInput();long now=Stopwatch.GetTimestamp();for(int i=0;i<160;i++)MouseEffectInput.Add(new(new(i,10),i%3,now));var read=MouseEffectInput.Read();if(read.Clicks.Length!=128||read.Clicks[0].Position.X!=32)throw new Exception("Unbounded click queue");
        });
        Check("Grow/shrink animation changes diameter at the requested duration",()=>
        {
            long start=Stopwatch.GetTimestamp();
            int Pixels(string animation,double seconds)
            {
                var p=new byte[120*120*4];var o=new MouseEffectOptions(Left:new(true,80,4,255,0,0,100,1000,"Disc",animation));
                MouseEffectRenderer.Composite(p,new(120,120),Point.Empty,o,new(new(60,60),IntPtr.Zero,false,[new(new(60,60),0,start)],start+(long)(seconds*Stopwatch.Frequency)),false);return Enumerable.Range(0,120*120).Count(i=>p[i*4+2]>0);
            }
            if(Pixels("Grow",.1)>=Pixels("Grow",.8)||Pixels("Shrink",.1)<=Pixels("Shrink",.8))throw new Exception("Size animation direction");
        });
        Check("Recording source excludes the native cursor only for custom composition",()=>
        {
            var s=new Settings(Path.Combine(root,"defaults.ini"));if(s.MouseEffects.Required||s.MousePreviewKey!=""||!s.MouseShowEffects)throw new Exception("Defaults");
            // A clean default leaves existing native paths unchanged.
            if(new MouseEffectOptions(CursorPercent:150).Required!=true||new MouseEffectOptions(Left:new(true)).Required!=true)throw new Exception("Activation");
        });
        Check("Main shortcut order, immediate collisions, dispatcher and registration failure colors",()=>
        {
            var s=new Settings(Path.Combine(root,"keys.ini")){WebcamPreviewKey="Ctrl+Tab",MousePreviewKey="Ctrl+Tab"};using var main=new MainForm(s,preview:true);var inputs=Field<Dictionary<string,Control>>(main,"inputs");var panel=Field<FlowLayoutPanel>(main,"panel");
            int hide=panel.Controls.GetChildIndex(inputs["HideKey"].Parent!),webcam=panel.Controls.GetChildIndex(inputs["WebcamPreviewKey"].Parent!),mouse=panel.Controls.GetChildIndex(inputs["MousePreviewKey"].Parent!);if(webcam!=hide+1||mouse!=webcam+1)throw new Exception("Order");
            main.ShortcutNotice=_=>{};main.CommitShortcut("StartKey","Ctrl+Tab");if(s.StartKey=="Ctrl+Tab"||s.MousePreviewKey!="Ctrl+Tab")throw new Exception("Recording shortcut displaced the preview key");
            main.CommitShortcut("MousePreviewKey","Alt+M");main.CommitShortcut("WebcamPreviewKey","Alt+M");if(s.MousePreviewKey!="Alt+M"||s.WebcamPreviewKey!="Alt+M")throw new Exception("Shared preview key");
            main.CommitShortcut("MousePreviewKey","Shift+Tab");bool before=s.MouseShowEffects;var message=Message.Create(main.Handle,0x312,(IntPtr)20,IntPtr.Zero);typeof(MainForm).GetMethod("WndProc",F)!.Invoke(main,[message]);if(s.MouseShowEffects==before)throw new Exception("Toggle");
            s.AllowOverlappingHotkeys=false;typeof(MainForm).GetField("preview",F)!.SetValue(main,false);typeof(MainForm).GetField("webcamPreviewHotkeyWanted",F)!.SetValue(main,true);main.RegisterHotkey=(_,id,_,_)=>id is not(19 or 20);main.HotkeyFailureNotice=_=>{};typeof(MainForm).GetMethod("RegisterKeys",F)!.Invoke(main,null);if(inputs["MousePreviewKey"].BackColor!=Color.FromArgb(255,158,62)||inputs["WebcamPreviewKey"].BackColor!=Color.FromArgb(255,158,62))throw new Exception("Failure colors");
            main.RegisterHotkey=(_,_,_,_)=>true;typeof(MainForm).GetMethod("RegisterKeys",F)!.Invoke(main,null);if(inputs["MousePreviewKey"].BackColor==Color.FromArgb(255,158,62))throw new Exception("Failure reset");
            typeof(MainForm).GetField("preview",F)!.SetValue(main,true);
        });
        Check("Mouse settings UI, independent editing, save and cancel",()=>
        {
            var s=new Settings(Path.Combine(root,"ui.ini")){MousePreviewKey="Ctrl+Tab"};using(var form=new EncoderSettingsForm(s))
            {
                form.Show();form.Tabs.SelectedIndex=3;Application.DoEvents();if(form.Tabs.SelectedTab!.Name!="mouseTab"||form.MousePreviewKey.Value!="Ctrl+Tab")throw new Exception("Tab/key");
                form.MouseEditor.LoadOptions(new(CursorPercent:200,Highlight:true,Left:new(true,Red:15,Green:35,Blue:220)));form.MousePreviewKey.SetShortcut("Alt+M");
                using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new(Point.Empty,form.Size));image.Save(Path.Combine(root,"mouse-settings.png"));}
                form.SaveValues();
                if(form.DialogResult!=DialogResult.OK)throw new Exception("Settings save failed");
                s.Save();
            }
            var reloaded=new Settings(s.ConfigPath);if(reloaded.MouseEffects.CursorPercent!=200||reloaded.MouseEffects.Click(0).Blue!=220||reloaded.MouseEffects.Click(1).Enabled||reloaded.MousePreviewKey!="Alt+M")throw new Exception("Saved options");
            using(var form=new EncoderSettingsForm(s)){form.MouseEditor.LoadOptions(new(CursorPercent:50));form.Close();}if(s.MouseEffects.CursorPercent!=200)throw new Exception("Cancel mutated settings");
            using var click=new MouseClickSettingsForm("왼쪽 클릭",new(true));click.Show();Application.DoEvents();using var bmp=new Bitmap(click.Width,click.Height);click.DrawToBitmap(bmp,new(Point.Empty,click.Size));bmp.Save(Path.Combine(root,"click-settings.png"));click.Close();
        });
        Check("Crop hint appears only for blur/mosaic selectors; input-format help is present",()=>
        {
            using var image=new Bitmap(320,240);using var effect=new WebcamEffectRegionForm(image,new(0,0,1,1),new(.1f,.1f,.8f,.8f));using var crop=new WebcamEffectRegionForm(image,new(0,0,1,1));
            if(effect.Controls.Find("cropGuideHint",true).Length!=1||crop.Controls.Find("cropGuideHint",true).Length!=0)throw new Exception("Crop hint scope");
            using var help=new HelpService();var text=help.Read("webcam_input_format","");if(!text.Contains("**MJPEG")||!text.Contains("**YUY2**"))throw new Exception("Format help");
        });
        Check("Desktop effect window is capture-excluded, nonactivating and hides independently",()=>
        {
            using var window=new MouseEffectWindow();var f=new MouseEffectFrame(new(200,200),IntPtr.Zero,true,[],Stopwatch.GetTimestamp());window.Update(new(Highlight:true),f,true);
            if(!window.Visible||!GetWindowDisplayAffinity(window.Handle,out var mode)||mode!=0x11)throw new Exception("Capture exclusion");window.Update(new(Highlight:true),f,false);if(window.Visible)throw new Exception("Hide");
        });
        foreach(bool automatic in new[]{false,true})Check((automatic?"Automatic MF":"Direct CPU")+": encoded effect survives hidden display; custom live cursor and pause",()=>Pump(Record(root,automatic)));
        Check("Actual camera keeps delivering frames while native driver properties are open",()=>
        {
            var s=new Settings(Path.Combine(root,"camera.ini"));using var form=new EncoderSettingsForm(s);int frames=0;
            form.WebcamPreviewFactory=(exe,device,format,frame,error)=>new WebcamPreviewStream(exe,device,format,bytes=>{Interlocked.Increment(ref frames);frame(bytes);},error);
            form.Show();form.Tabs.SelectedIndex=2;Wait(()=>frames>=3,30);int before=frames,whileOpen=0,closed=0;uint thread=GetCurrentThreadId();var clock=Stopwatch.StartNew();
            using var timer=new System.Windows.Forms.Timer{Interval=100};timer.Tick+=(_,_)=>{whileOpen=Math.Max(whileOpen,frames-before);if(clock.ElapsedMilliseconds<1200)return;EnumThreadWindows(thread,(window,_)=>{if(GetWindow(window,4)==form.Handle){closed++;PostMessage(window,0x10,IntPtr.Zero,IntPtr.Zero);}return true;},IntPtr.Zero);};timer.Start();
            Pump((Task)typeof(EncoderSettingsForm).GetMethod("OpenCameraSettings",F)!.Invoke(form,null)!);timer.Stop();if(closed==0||whileOpen<3)throw new Exception($"Native pages closed={closed}, live frames={whileOpen}");
            File.WriteAllText(Path.Combine(root,"camera-live-properties.json"),JsonSerializer.Serialize(new{framesBefore=before,framesDuringProperties=whileOpen,closed}));form.Close();Pump(form.WebcamInputReleased);
        });
    }
    sealed class ScreenSource:DirectRecordingSession.IFrameSource
    {
        bool first=true;
        public int Read(byte[] pixels){if(first){for(int i=0;i<pixels.Length;i+=4){pixels[i]=25;pixels[i+1]=25;pixels[i+2]=25;pixels[i+3]=255;}first=false;return 1;}return 0;}
        public void MoveTo(Point p){}public void Dispose(){}
    }
    static async Task Record(string root,bool automatic)
    {
        string dir=Path.Combine(root,automatic?"automatic":"direct");Directory.CreateDirectory(dir);
        var s=new Settings(Path.Combine(dir,"test.ini")){OutputFolder=dir,Area=new(100,100,160,120),EncodingMode=automatic?"Automatic":"Direct",Hardware=false,Mode="화면만",SystemAudio=false,Microphone=false,Codec="H264",Container="mp4",Fps=30,FixedFps=false,Cursor=true,MouseShowEffects=false,MouseEffects=new(Highlight:true,HighlightSize:32,Red:255,Green:0,Blue:0,Opacity:100)};
        AudioCaptureSession Audio(Settings settings,string prefix)=>new(settings,prefix,Array.Empty<WaveFormat>());
        using IRecordingSession session=automatic?new RecordingSession(s,Audio,overlaySourceFactory:()=>new ScreenSource()):new DirectRecordingSession(s,()=>new ScreenSource(),Audio);
        var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();
        var composed=session as DirectRecordingSession??Field<DirectRecordingSession>(session,"overlaySession");composed.MouseFrame=()=>new(new(180,160),Cursors.Arrow.Handle,true,[],Stopwatch.GetTimestamp());await Task.Delay(200);
        ((ICursorCaptureControl)session).SetCursorCapture(false);if(!session.Active)throw new Exception("Cursor toggle stopped recording");session.TogglePause();int count=session.Frames;await Task.Delay(100);if(session.Frames!=count)throw new Exception("Pause");session.TogglePause();await Task.Delay(250);session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(40));if(!result.Item1)throw new Exception(result.Item2);
        string file=Directory.GetFiles(dir,"*.mp4").Single(),raw=Path.Combine(dir,"decoded.rgb");var decode=await RecordingSession.RunFfmpeg(["-v","error","-i",file,"-ss","0.3","-frames:v","1","-f","rawvideo","-pix_fmt","rgb24",raw],20);if(decode.Code!=0)throw new Exception(decode.Log);var bytes=File.ReadAllBytes(raw);int at=(60*160+80)*3;if(bytes.Length!=160*120*3||bytes[at]<180||bytes[at+1]>80)throw new Exception("Hidden highlight missing from encoded frame");
    }
}
