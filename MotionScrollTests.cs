using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class MotionScrollTests
{
    const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int command);
    static void Raise(object target,string method,object value)=>target.GetType().GetMethod(method,Flags)!.Invoke(target,new[]{value});
    static T Field<T>(object target,string name)=>(T)target.GetType().GetField(name,Flags)!.GetValue(target)!;
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{L.Load("ko-KR");action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"motion-scroll-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        Check("New defaults / existing explicit INI keys and disabled shortcuts preserved / collisions",()=>
        {
            var f=Path.Combine(directory,"fresh.ini");var fresh=new Settings(f);if(fresh.ClientScreenshotKey!="Ctrl+Shift+C"||fresh.RegionScreenshotKey!="Ctrl+Shift+F")throw new Exception("New defaults");
            File.WriteAllText(f,"[Recorder]\nClientScreenshotKey=Ctrl+Shift+F\nRegionScreenshotKey=Alt+4\n");var saved=new Settings(f);if(saved.ClientScreenshotKey!="Ctrl+Shift+F"||saved.RegionScreenshotKey!="Alt+4")throw new Exception("Old bindings overwritten");
            File.WriteAllText(f,"[Recorder]\nClientScreenshotKey=\nRegionScreenshotKey=\n");saved=new Settings(f);if(saved.ClientScreenshotKey!=""||saved.RegionScreenshotKey!="")throw new Exception("Disabled overwritten");
            File.WriteAllText(f,"[Recorder]\nClientScreenshotKey=Ctrl+Shift+F\n");saved=new Settings(f);if(saved.ClientScreenshotKey!="Ctrl+Shift+F"||saved.RegionScreenshotKey!="")throw new Exception("New default conflicts with stored client shortcut");
            File.WriteAllText(f,"[Recorder]\nCaptureCopyKey=Ctrl+Shift+C\n");saved=new Settings(f);if(saved.CaptureCopyKey!="Ctrl+Shift+C"||saved.ClientScreenshotKey!="")throw new Exception("New default conflicts with stored local shortcut");
        });
        Check("Recording rectangle step increases with hold, capped; tap and first repeat remain one pixel",()=>
        {
            if(AreaForm.ArrowStep(0)!=1||AreaForm.ArrowStep(200)!=1||AreaForm.ArrowStep(599)!=1||AreaForm.ArrowStep(600)!=2||AreaForm.ArrowStep(800)!=3||AreaForm.ArrowStep(10000)!=20)throw new Exception("Acceleration curve");
            using var area=new AreaForm(new Rectangle(100,150,600,448));Raise(area,"OnKeyDown",new KeyEventArgs(Keys.Right));if(area.CaptureArea.X!=101)throw new Exception("Tap");
            var timer=Field<System.Windows.Forms.Timer>(area,"moveTimer");if(timer.Interval!=200)throw new Exception("First delay");Raise(timer,"OnTick",EventArgs.Empty);if(area.CaptureArea.X!=102||timer.Interval!=25)throw new Exception("First repeat");
            Thread.Sleep(650);int before=area.CaptureArea.X;Raise(timer,"OnTick",EventArgs.Empty);if(area.CaptureArea.X-before<2)throw new Exception("Held movement not accelerated");
            Raise(area,"OnKeyUp",new KeyEventArgs(Keys.Right));before=area.CaptureArea.X;Raise(area,"OnKeyDown",new KeyEventArgs(Keys.Right));if(area.CaptureArea.X-before!=1)throw new Exception("Hold did not reset");Raise(area,"OnKeyUp",new KeyEventArgs(Keys.Right));
        });
        Check("Capture arrows: initial 200ms timer only, every subsequent operation is one pixel",()=>
        {
            using var desktop=new FrozenDesktop(new Rectangle(0,0,640,480),new byte[640*480*4]);using var picker=new FrozenSelectionForm(desktop,Config("repeat"),false);long now=0;picker.MotionClock=()=>now;picker.SetPointer(new Point(100,100));picker.HandleKey(Keys.Enter);picker.HandleKey(Keys.Right);
            var timer=Field<System.Windows.Forms.Timer>(picker,"repeat");if(timer.Interval!=200||picker.Selection.Width!=2)throw new Exception("Initial step/delay");now=199;picker.SynchronizeMotion(now);if(picker.Selection.Width!=2)throw new Exception("Repeated during initial delay");
            now=200;Raise(timer,"OnTick",EventArgs.Empty);if(timer.Enabled||picker.Selection.Width!=3)throw new Exception("Periodic timer still enabled");
            for(int i=0;i<20;i++){int width=picker.Selection.Width;now+=9;picker.SynchronizeMotion(now);if(picker.Selection.Width!=width)throw new Exception("Repeated before 10ms");picker.SynchronizeMotion(++now);if(picker.Selection.Width-width!=1)throw new Exception("Capture accelerated");}
            Raise(picker,"OnKeyUp",new KeyEventArgs(Keys.Right));int stopped=picker.Selection.Width;picker.SynchronizeMotion(++now);if(picker.Selection.Width!=stopped)throw new Exception("Release did not stop repetition");
        });
        Check("Real UI message loop repeats with coalesced preview frames and yields to key-up and cancel",()=>
        {
            var oldCursor=Cursor.Position;try
            {
                var bounds=Screen.PrimaryScreen!.Bounds;using var desktop=new FrozenDesktop(bounds,new byte[bounds.Width*bounds.Height*4]);using var picker=new FrozenSelectionForm(desktop,Config("idle-loop"),false);var clock=new Stopwatch();bool progressed=false,stable=false;string? error=null;int stoppedWidth=0;long stoppedAt=0;
                using var probe=new System.Windows.Forms.Timer{Interval=15};
                probe.Tick+=(s,e)=>
                {
                    if(clock.ElapsedMilliseconds>2000){error="UI loop did not progress/yield";picker.Close();return;}
                    var timer=Field<System.Windows.Forms.Timer>(picker,"repeat");
                    if(!progressed&&picker.Selection.Width>=8){progressed=true;if(timer.Enabled)error="Periodic timer still running";PostMessage(picker.Handle,0x101,(IntPtr)Keys.Right,IntPtr.Zero);stoppedAt=clock.ElapsedMilliseconds;}
                    else if(progressed&&clock.ElapsedMilliseconds-stoppedAt>=40){if(stoppedWidth==0){stoppedWidth=picker.Selection.Width;stoppedAt=clock.ElapsedMilliseconds;}else{stable=stoppedWidth==picker.Selection.Width;picker.HandleKey(Keys.Escape);}}
                };
                picker.Shown+=(s,e)=>{picker.SetPointer(bounds.Location+new Size(100,100));picker.HandleKey(Keys.Enter);clock.Start();picker.HandleKey(Keys.Right);probe.Start();};Application.Run(picker);probe.Stop();
                if(error!=null||!progressed||!stable)throw new Exception(error??"Time-based repeat / release stability");
            }
            finally{Cursor.Position=oldCursor;}
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check("Focus restoration keeps scroll; wheel and intentional navigation still work "+code,()=>
        {
            var settings=Config("scroll-"+code);settings.Language=code;using var main=new MainForm(settings,preview:true);main.Show();ShowWindow(main.Handle,5);Application.DoEvents();
            var panel=Field<MainSettingsPanel>(main,"panel");var inputs=Field<Dictionary<string,Control>>(main,"inputs");panel.AutoScrollPosition=new Point(0,int.MaxValue);Application.DoEvents();var before=panel.AutoScrollPosition;if(before.Y>=0)throw new Exception("No scroll range");
            Raise(main,"OnDeactivate",EventArgs.Empty);panel.ScrollControlIntoView(inputs["Quality"]);if(panel.AutoScrollPosition!=before)throw new Exception("Inactive focus changed position");
            Raise(main,"OnActivated",EventArgs.Empty);panel.ScrollControlIntoView(inputs["Quality"]);if(panel.AutoScrollPosition!=before)throw new Exception("Activation focus changed position");Application.DoEvents();if(panel.PreserveFocusScroll)throw new Exception("Activation guard not released");
            panel.ScrollControlIntoView(inputs["Quality"]);if(panel.AutoScrollPosition.Y<=before.Y)throw new Exception("Intentional navigation disabled");
            panel.AutoScrollPosition=new Point(0,int.MaxValue);before=panel.AutoScrollPosition;var filter=Field<FormWheelFilter>(main,"wheelFilter");var quality=(ComboBox)inputs["Quality"];string value=quality.Text;
            var message=Message.Create(quality.Handle,0x20A,(IntPtr)(120<<16),IntPtr.Zero);if(!filter.PreFilterMessage(ref message)||quality.Text!=value||panel.AutoScrollPosition.Y<=before.Y)throw new Exception("Wheel scroll/quality change");
            using var image=new Bitmap(main.Width,main.Height);main.DrawToBitmap(image,new Rectangle(Point.Empty,main.Size));image.Save(Path.Combine(directory,code+"-scroll.png"));main.Close();
        });
        Check("Three-language registration failure wording and new shortcut help",()=>
        {
            foreach(string code in new[]{"ko-KR","en-US"})
            {
                L.Load(code);string text=L.T("ui.100");if(code=="ko-KR"&&text!="단축키 등록 실패 또는 다른 프로그램과 충돌 : ")throw new Exception("Exact Korean wording");if(code=="en-US"&&!text.StartsWith("Shortcut"))throw new Exception("English wording");
                foreach(string topic in new[]{"client_screenshot","active_window_screenshot"})if(File.Exists(Path.Combine(L.DirectoryPath,topic+".md")))throw new Exception("Obsolete capture shortcut help remains");
            }
        });
        L.Load("ko-KR");
    }
}
