using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class DrawingInteractionTests
{
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,F)!.GetValue(o)!;
    static void Set(object o,string name,object v)=>o.GetType().GetField(name,F)!.SetValue(o,v);
    static object? Call(object o,string name,params object[] args)=>o.GetType().GetMethod(name,F,null,args.Select(a=>a.GetType()).ToArray(),null)!.Invoke(o,args);
    static void Pump(int ms=40){var end=Environment.TickCount64+ms;do{Application.DoEvents();Thread.Sleep(2);}while(Environment.TickCount64<end);}
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern IntPtr GetWindowLongPtr(IntPtr h,int index);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    [StructLayout(LayoutKind.Sequential)]struct NativeRect{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out NativeRect rectangle);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr h,uint direction);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    static bool Above(IntPtr upper,IntPtr lower)
    {
        for(var h=GetWindow(upper,2);h!=IntPtr.Zero;h=GetWindow(h,2))if(h==lower)return true;
        return false;
    }
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        void Trace(string value)=>File.AppendAllText(Path.Combine(root,"trace.txt"),value+"\n");
        void Check(string name,Action action){if(Environment.GetEnvironmentVariable("FREEDOM_TEST_FILTER") is {Length:>0} filter&&!name.Contains(filter,StringComparison.OrdinalIgnoreCase))return;Trace("START "+name);try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"drawing-interaction-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name)=>new(Path.Combine(root,name+".ini")){Language=name.StartsWith("en-US")?"en-US":"ko-KR",OutputFolder=root,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",DrawingToggleKey="",WebcamPreviewKey="",MousePreviewKey="",SystemAudio=false,Microphone=false,Webcam=false};
        Check("Native mouse hook matcher owns complete drawing gestures and releases pointer/UI clicks",()=>
        {
            var packets=new List<DrawingMouseGate.Packet>();using var gate=new DrawingMouseGate(packets.Add);var cfg=new DrawingMouseGate.Configuration(true,new(0,0,400,400),[new(100,100,50,50)],[],3);gate.Configure(cfg);
            if(!gate.Process(0x201,new(50,50))||gate.Process(0x200,new(500,500))||!gate.Process(0x202,new(500,500))||packets.Count!=3)throw new Exception("Gesture leaked");
            if(gate.Process(0x201,new(110,110))||gate.Process(0x201,new(30,30),true)||gate.Process(0x201,new(-10,0)))throw new Exception("UI/outside swallowed");
            gate.Process(0x201,new(20,20));gate.Configure(cfg with{Enabled=false,Epoch=4});int n=packets.Count;if(!gate.Process(0x202,new(200,200))||packets.Count!=n||gate.Process(0x201,new(20,20)))throw new Exception("Disabled/stale release");
            gate.Configure(cfg with{Epoch=5});foreach(var (down,up) in new[]{(0x204,0x205),(0x207,0x208)}){if(!gate.Process(down,new(20,20))||!gate.Process(up,new(800,800)))throw new Exception("Button ownership");}
        });
        Check("Cursor movement crosses all drawing boundaries and UI exclusions without suppressing OS movement",()=>
        {
            var packets=new List<DrawingMouseGate.Packet>();using var gate=new DrawingMouseGate(packets.Add);var cfg=new DrawingMouseGate.Configuration(true,new(-400,-200,400,400),[new(-300,-100,30,30)],[],8);gate.Configure(cfg);
            foreach(var p in new[]{new Point(-401,0),new(-399,0),new(-1,0),new(0,0),new(-200,-201),new(-200,-199),new(-200,199),new(-200,200),new(-290,-90),new(-200,0)})if(gate.Process(0x200,p))throw new Exception("Movement swallowed at "+p);
            if(!gate.Process(0x201,new(-200,0)))throw new Exception("Drawing down leaked");foreach(var p in new[]{new Point(-450,0),new(-200,0),new(50,0),new(-200,0)})if(gate.Process(0x200,p))throw new Exception("Drag movement swallowed");if(!gate.Process(0x202,new(-200,0))||packets[^1].Message!=0x202)throw new Exception("Drawing release leaked");
            gate.Configure(cfg with{Enabled=false});if(gate.Process(0x200,new(-200,0))||gate.Process(0x201,new(-200,0)))throw new Exception("Pointer mode blocked");
        });
        Check("Drawing over own main window routes queued pointer packets instead of activating underlying controls",()=>
        {
            using var main=new MainForm(Config("own-main"),preview:true);main.ShowInTaskbar=false;main.Show();Pump();var c=Field<DrawingController>(main,"drawingController");c.Document.SetEnabled(true);var capture=main.Bounds;c.Update(capture,true);c.Select(DrawingTool.Line);c.Update(capture,true);var gate=Field<DrawingMouseGate>(c,"mouseGate");
            var p=new Point(capture.Left+25,capture.Top+50);if(c.Input.Exclusions.Any(r=>r.Contains(p)))throw new Exception("Main still excluded");
            if(!gate.Process(0x201,p)||gate.Process(0x200,new(p.X+80,p.Y+60))||!gate.Process(0x202,new(p.X+80,p.Y+60)))throw new Exception("Drawing not intercepted");Pump();if(c.Document.Snapshot.Items.Length!=1||c.Document.Snapshot.Items[0].Tool!=DrawingTool.Line)throw new Exception("No committed queued stroke");
            int n=c.Document.Snapshot.Items.Length;gate.Process(0x201,p);c.Select(DrawingTool.Pencil);gate.Process(0x202,p);Pump();if(c.Document.Snapshot.Items.Length!=n)throw new Exception("Stale gesture committed");c.Select(DrawingTool.Pointer);if(gate.Process(0x201,p))throw new Exception("Pointer blocked");c.Update(capture,false);main.Close();
        });
        Check("Open nonmodal drawing menu keeps outside drawing active and menu rectangles interactive",()=>
        {
            using var main=new MainForm(Config("popup"),preview:true);var c=Field<DrawingController>(main,"drawingController");c.Document.SetEnabled(true);c.Select(DrawingTool.Pencil);var capture=new Rectangle(60,100,550,380);c.Update(capture,true);Trace("before popup");Call(c.Toolbar,"ShowValue",DrawingTool.Width);Trace("after popup");Pump();Trace("after pump");c.Update(capture,true);Trace("after update");var popup=c.Toolbar.ValuePopup!;if(popup.AutoClose||c.InputSuspended||!c.Input.Visible)throw new Exception("Menu still modal");var gate=Field<DrawingMouseGate>(c,"mouseGate");var p=new Point(90,160);if(popup.Bounds.Contains(p))throw new Exception("Fixture overlap");gate.Process(0x201,p);gate.Process(0x200,new(180,220));gate.Process(0x202,new(180,220));Pump();if(!popup.Visible||c.Document.Snapshot.Items.Length!=1)throw new Exception("Outside stroke lost");if(gate.Process(0x201,new(popup.Left+15,popup.Top+15)))throw new Exception("Popup click intercepted");
            Trace("before reset");((Button)popup.Items.OfType<ToolStripControlHost>().Single().Control.Controls.Find("resetCurrent",true).Single()).PerformClick();Trace("after reset");Pump();if(popup.Items.OfType<ToolStripControlHost>().Single().Control.Controls.Find("closeDrawingSettings",true).Length!=1)throw new Exception("Reset removed close");popup.Close();Pump();c.Update(capture,true);if(!c.Toolbar.Visible||!c.Input.Visible)throw new Exception("Toolbar lost");c.Update(capture,false);
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": final popup bounds, live square number preview, zero border default and reset header",()=>
        {
            L.Load(code);using var main=new MainForm(Config(code),preview:true);var c=Field<DrawingController>(main,"drawingController");c.Document.SetEnabled(true);var work=Screen.PrimaryScreen!.WorkingArea;var capture=new Rectangle(work.Left+20,Math.Max(work.Top+20,work.Bottom-180),400,150);c.Select(DrawingTool.Number);c.Update(capture,true);Trace("before popup");Call(c.Toolbar,"ShowValue",DrawingTool.Width);Trace("after popup");Pump();Trace("after pump");c.Update(capture,true);Trace("after update");var popup=c.Toolbar.ValuePopup!;var panel=popup.Items.OfType<ToolStripControlHost>().Single().Control;var preview=(DrawingNumberPreview)panel.Controls.Find("numberPreview",true).Single();if(preview.Width!=preview.Height||preview.Width<120)throw new Exception("Missing square preview");
            var border=(NumericUpDown)panel.Controls.Find("lineWidth",true).Single();if(border.Value!=0||L.T("draw.numberBorderWidth")=="draw.numberBorderWidth")throw new Exception("Border default/label");using(var image=new Bitmap(preview.Width,preview.Height)){preview.DrawToBitmap(image,preview.ClientRectangle);var bytes1=image.GetPixel(80,90);c.Numbers=c.Numbers with{Fill=Color.Red.ToArgb(),Size=150};preview.DrawToBitmap(image,preview.ClientRectangle);if(image.GetPixel(80,90)==bytes1)throw new Exception("Preview did not reflect values");}
            if(!work.Contains(popup.Bounds))throw new Exception("Actual popup intersects taskbar "+popup.Bounds);using(var image=new Bitmap(panel.Width,panel.Height)){panel.DrawToBitmap(image,panel.ClientRectangle);image.Save(Path.Combine(root,code+"-number-settings.png"));}popup.Close();Pump();c.Update(capture,false);
            var s=Config(code+"-header");s.Language=code;using var settings=new EncoderSettingsForm(s);settings.ShowInTaskbar=false;settings.Show();Pump();var note=settings.Controls.Find("resetSettingsNote",true).Single();var reset=settings.Controls.Find("resetAllSettings",true).Single();if(!note.Text.Contains('\n')||note.Width>450||note.Right!=reset.Right||note.RectangleToScreen(note.ClientRectangle).IntersectsWith(settings.ExcludeMainWindow.RectangleToScreen(settings.ExcludeMainWindow.ClientRectangle)))throw new Exception("Note layout "+note.Bounds+" / "+settings.ExcludeMainWindow.Bounds);using(var image=new Bitmap(settings.Width,settings.Height)){settings.DrawToBitmap(image,new(Point.Empty,image.Size));image.Save(Path.Combine(root,code+"-recording-settings.png"));}settings.Close();
            c.Select(DrawingTool.Line);using(var image=new Bitmap(32,30)){c.Toolbar.Buttons[DrawingTool.Line].DrawToBitmap(image,new(0,0,32,30));if(image.GetPixel(2,2)!=Color.FromArgb(125,180,235))throw new Exception("Selection highlight");}
        });
        Check("Popup enforces native taskbar clearance after late reposition and scrolls oversized settings",()=>
        {
            using var main=new MainForm(Config("taskbar"),preview:true);var c=Field<DrawingController>(main,"drawingController");c.Document.SetEnabled(true);var work=Screen.PrimaryScreen!.WorkingArea;var capture=new Rectangle(work.Left+40,work.Bottom-180,400,150);
            foreach(var tool in new[]{DrawingTool.Pencil,DrawingTool.Number,DrawingTool.Text})
            {
                c.Select(tool);c.Update(capture,true);Call(c.Toolbar,"ShowValue",DrawingTool.Width);Pump(250);var popup=c.Toolbar.ValuePopup!;var anchor=c.Toolbar.Buttons[DrawingTool.Width].PointToScreen(Point.Empty);var safe=DrawingSettingsPopup.SafeBounds(DrawingSettingsPopup.WorkingArea(anchor));
                SetWindowPos(popup.Handle,new(-1),safe.Right-10,work.Bottom-5,popup.Width,popup.Height,0x10);Pump(250);GetWindowRect(popup.Handle,out var actual);if(!safe.Contains(Rectangle.FromLTRB(actual.Left,actual.Top,actual.Right,actual.Bottom)))throw new Exception("Native popup crossed safe bounds");
                var panel=popup.Items.OfType<ToolStripControlHost>().Single().Control;panel.Controls.Add(new Panel{Width=50,Height=safe.Height+100});panel.PerformLayout();Pump(500);GetWindowRect(popup.Handle,out actual);if(actual.Bottom>safe.Bottom||actual.Top<safe.Top||panel is not FlowLayoutPanel {AutoScroll:true})throw new Exception("Tall settings not scrollable inside safe bounds");int width=popup.Width;Pump(450);if(popup.Width!=width)throw new Exception("Periodic layout changed width");popup.Close();Pump();
            }
            c.Update(capture,false);
            foreach(var workArea in new[]{new Rectangle(-1920,0,1920,1040),new(0,-1440,2560,1400)}){var safe=DrawingSettingsPopup.SafeBounds(workArea);if(safe.Bottom!=workArea.Bottom-60)throw new Exception("Bottom margin");var at=DrawingToolbar.OptionsLocation(new(workArea.Right,workArea.Bottom),new(300,500),workArea);if(!safe.Contains(new Rectangle(at,new(300,500))))throw new Exception("Negative-monitor clamp");}
        });
        Check("Modeless settings permit recording start/pause/stop while locking edits until finalization",()=>
        {
            using var main=new MainForm(Config("record-settings"),preview:true);main.ShowInTaskbar=false;main.Show();Pump();var fake=new Session();main.RecordingSessionFactory=_=>fake;Call(main,"OpenAdvancedSettings",0);Pump();var dialog=Field<EncoderSettingsForm>(main,"activeEncoderSettings");if(!main.Enabled||dialog.Modal)throw new Exception("Settings still modal");
            var ready=System.Diagnostics.Stopwatch.StartNew();
            while(!Field<bool>(dialog,"settingsReady")&&ready.ElapsedMilliseconds<5000)Pump(10);
            if(!Field<bool>(dialog,"settingsReady")||!dialog.Tabs.Enabled||!dialog.Save.Enabled)throw new Exception("Settings not ready before start");
            Set(main,"capturingKey",true);SendMessage(main.Handle,0x312,(IntPtr)1,IntPtr.Zero);if(fake.Active)throw new Exception("Key capture started recording");Set(main,"capturingKey",false);
            SendMessage(main.Handle,0x312,(IntPtr)1,IntPtr.Zero);if(!fake.Active||dialog.Tabs.Enabled||dialog.Save.Enabled||!dialog.Visible)throw new Exception("Recording/edit lock failed");SendMessage(main.Handle,0x312,(IntPtr)2,IntPtr.Zero);if(!fake.Paused)throw new Exception("Pause blocked");SendMessage(main.Handle,0x312,(IntPtr)1,IntPtr.Zero);if(!fake.Finalizing||dialog.Tabs.Enabled)throw new Exception("Stop/finalize lock");fake.Finish();Pump();if(!dialog.Tabs.Enabled||!dialog.Save.Enabled)throw new Exception("Unlock after completion");dialog.CancelButton!.PerformClick();Pump();if(!dialog.IsDisposed||Field<EncoderSettingsForm?>(main,"activeEncoderSettings") is not null)throw new Exception("Modeless cancel did not close");main.Close();
        });
        Check("Shortcut editor remains modeless; observer recording command and row locks work while it is open",()=>
        {
            var s=Config("record-shortcuts");using var main=new MainForm(s,preview:true);main.ShowInTaskbar=false;main.Show();Pump();var fake=new Session();main.RecordingSessionFactory=_=>fake;Call(main,"OpenTargetShortcuts");Pump();var dialog=Field<Form>(main,"shortcutDialog");if(dialog.Modal||!main.Enabled)throw new Exception("Shortcut editor modal");Set(main,"capturingKey",false);int epoch=Field<int>(main,"keyEpoch");Call(main,"HandleObservedKey",1,epoch);if(!fake.Active)throw new Exception("Observer recording blocked");var inputs=Field<Dictionary<string,Control>>(main,"inputs");if(inputs["SelectAreaKey"].Enabled)throw new Exception("Shortcut editor not locked");SendMessage(main.Handle,0x312,(IntPtr)1,IntPtr.Zero);fake.Finish();Pump();dialog.CancelButton!.PerformClick();Pump();if(!dialog.IsDisposed)throw new Exception("Editor close failed");main.Close();
        });
        Check("Ink is visible over settings and drawing menus while click exclusions remain active",()=>
        {
            using var main=new MainForm(Config("zorder"),preview:true);main.ShowInTaskbar=false;main.Show();Pump();Call(main,"OpenAdvancedSettings",0);Pump();var dialog=Field<EncoderSettingsForm>(main,"activeEncoderSettings");var c=Field<DrawingController>(main,"drawingController");c.Document.SetEnabled(true);c.Select(DrawingTool.Pencil);var capture=Screen.PrimaryScreen!.Bounds;c.Update(capture,true);Pump();if(!main.Enabled||!c.Input.Visible||(GetWindowLongPtr(dialog.Handle,-20).ToInt64()&8)==0)throw new Exception("Settings not interactive above drawing");var gate=Field<DrawingMouseGate>(c,"mouseGate");var inside=dialog.PointToScreen(new Point(30,50));if(gate.Process(0x201,inside))throw new Exception("Settings click stolen");var outside=new Point(capture.Left+5,capture.Top+5);if(c.Input.Exclusions.Any(r=>r.Contains(outside)))throw new Exception("Fixture covered");gate.Process(0x201,outside);gate.Process(0x200,new(outside.X+40,outside.Y+40));gate.Process(0x202,new(outside.X+40,outside.Y+40));Pump();if(c.Document.Snapshot.Items.Length!=1)throw new Exception("Settings prevented outside drawing");
            c.Document.Commit(new(DrawingTool.Line,[new((inside.X-capture.X-12)/(float)capture.Width,(inside.Y-capture.Y)/(float)capture.Height),new((inside.X-capture.X+12)/(float)capture.Width,(inside.Y-capture.Y)/(float)capture.Height)],new(Color.Red.ToArgb(),8)));
            c.Update(capture,true);
            var layers=Field<List<DrawingInkWindow>>(c,"ink");
            if(!Above(layers[^1].Handle,dialog.Handle)||gate.Process(0x201,inside))throw new Exception("Ink must show over settings while its clicks pass through");
            Call(c.Toolbar,"ShowValue",DrawingTool.Width);Pump();c.Update(capture,true);
            var popup=c.Toolbar.ValuePopup!;
            if(!Above(layers[^1].Handle,popup.Handle))throw new Exception("Ink is hidden under the drawing options menu");
            popup.Close();c.Update(capture,false);if((GetWindowLongPtr(dialog.Handle,-20).ToInt64()&8)!=0)throw new Exception("Temporary topmost not restored");dialog.Close();Pump();main.Close();
        });

        Check("Drawing toolbar click raises the recording area without taking keyboard focus",()=>
        {
            using var main=new MainForm(Config("toolbar-raises-area"),preview:true);
            main.Show();Pump();
            var area=Field<AreaForm>(main,"area");
            var c=Field<DrawingController>(main,"drawingController");
            c.Document.SetEnabled(true);
            c.Select(DrawingTool.Pencil);
            area.Show();
            Call(main,"OpenAdvancedSettings",0);Pump();
            var dialog=Field<EncoderSettingsForm>(main,"activeEncoderSettings");
            var capture=new Rectangle(dialog.Left+40,dialog.Top+80,350,250);
            area.SetArea(capture);
            c.Update(capture,true);
            dialog.Activate();Pump();
            if(!Above(dialog.Handle,area.Handle))throw new Exception("Settings did not start above the recording area");
            var foreground=GetForegroundWindow();
            c.Toolbar.Buttons[DrawingTool.Line].PerformClick();
            var order=Field<DrawingUiExclusions>(c,"uiExclusions");
            long batches=order.OrderBatches;
            for(int i=0;i<4;i++){c.Update(capture,true);Pump();}
            if(!Above(area.Handle,dialog.Handle)||!Above(c.Toolbar.Handle,area.Handle)||
                foreground!=GetForegroundWindow()||order.OrderBatches!=batches)
                throw new Exception("Toolbar click changed focus or failed to keep the recording area in front");
            area.Hide();
            c.Toolbar.Buttons[DrawingTool.Pointer].PerformClick();
            if(area.Visible)throw new Exception("Toolbar click showed a hidden recording area");
            c.Update(capture,false);
            dialog.Close();
        });

        Check("Encoder combo popup stays open while drawing windows are updated",()=>
        {
            var settings=Config("encoder-combo-popup");
            using var main=new MainForm(settings,preview:true);
            main.Show();Pump();
            var c=Field<DrawingController>(main,"drawingController");
            var area=Field<AreaForm>(main,"area");
            var work=Screen.PrimaryScreen!.WorkingArea;
            area.SetArea(new Rectangle(work.Left+70,work.Top+190,500,300));
            area.Show();
            c.Document.SetEnabled(true);
            c.Select(DrawingTool.Pencil);
            c.Update(area.CaptureArea,true);
            var order=Field<DrawingUiExclusions>(c,"uiExclusions");
            using var dialog=new H264AdvancedForm(settings);
            var combo=Field<ComboBox>(dialog,"profile");
            if(combo.Items.Count<2)
            {
                combo.Items.Clear();
                combo.Items.AddRange(["Auto","Main"]);
            }
            dialog.Show(main);Pump();
            c.Update(area.CaptureArea,true);
            combo.Focus();
            combo.DroppedDown=true;Pump();
            if(!combo.DroppedDown)throw new Exception("Native dropdown fixture did not open");

            long batches=order.OrderBatches;
            c.Toolbar.Buttons[DrawingTool.Line].PerformClick();
            for(int i=0;i<8;i++)
            {
                c.Update(area.CaptureArea,true);
                Pump();
                if(!combo.DroppedDown||order.OrderBatches!=batches)
                    throw new Exception("Drawing overlay reordering disturbed the dropdown");
            }
            combo.DroppedDown=false;
            c.Update(area.CaptureArea,true);Pump();
            if(order.OrderBatches<=batches)throw new Exception("Drawing overlay reordering did not resume");
            dialog.Close();
            c.Update(area.CaptureArea,false);
        });

        Check("Drawing starts and reopens in mouse operation mode",()=>
        {
            var settings=Config("drawing-pointer-default");
            settings.DrawingEnabled=true;
            using var main=new MainForm(settings,preview:true);
            main.Show();Pump();
            var controller=Field<DrawingController>(main,"drawingController");
            var toggle=(CheckBox)Field<Dictionary<string,Control>>(main,"inputs")["Drawing"];
            var canvas=new Rectangle(60,100,480,320);
            void VerifyPointer()
            {
                controller.Update(canvas,true);
                if(!toggle.Checked||!controller.Document.Snapshot.Enabled||!controller.Toolbar.Visible||
                    controller.Tool!=DrawingTool.Pointer||controller.Input.Visible)
                    throw new Exception("Drawing did not start in mouse operation mode");
            }
            VerifyPointer();
            controller.Toolbar.Buttons[DrawingTool.Pencil].PerformClick();
            if(controller.Tool!=DrawingTool.Pencil||!controller.Input.Visible)
                throw new Exception("Pencil could not be selected");
            controller.Document.Commit(new(DrawingTool.Line,[new(.2f,.3f),new(.5f,.5f)],new(Color.Red.ToArgb(),4)));
            toggle.Checked=false;
            toggle.Checked=true;
            VerifyPointer();
            if(controller.Document.Snapshot.Items.Length!=1)throw new Exception("Reopening drawing lost existing ink");
        });

        Check("Real FFV1 session starts and saves through main hotkey while settings are open",()=>
        {
            var s=Config("real-record");s.Area=new(0,0,160,160);s.RectangleArea=s.Area;s.Codec="FFV1";s.Container="mkv";s.EncodingMode="Direct";s.FixedFps=false;s.Fps=30;s.OutputFolder=Path.Combine(root,"real-record");Directory.CreateDirectory(s.OutputFolder);using var main=new MainForm(s,preview:true);main.ShowInTaskbar=false;main.Show();Pump();DirectRecordingSession? actual=null;bool completed=false,ok=false;string message="";
            main.RecordingSessionFactory=options=>{actual=new DirectRecordingSession(options,()=>new ScreenFixture(),(a,p)=>new AudioCaptureSession(a,p,Array.Empty<NAudio.Wave.WaveFormat>()));actual.Completed+=(success,text)=>{ok=success;message=text;completed=true;};return actual;};
            Call(main,"OpenAdvancedSettings",0);Pump();var dialog=Field<EncoderSettingsForm>(main,"activeEncoderSettings");SendMessage(main.Handle,0x312,(IntPtr)1,IntPtr.Zero);if(actual?.Active!=true)throw new Exception("Real encoder did not start");Pump(300);SendMessage(main.Handle,0x312,(IntPtr)1,IntPtr.Zero);var deadline=Environment.TickCount64+30000;while(!completed&&Environment.TickCount64<deadline)Pump(20);Pump();if(!completed||!ok)throw new Exception("Real save failed "+message);if(!dialog.Visible||!dialog.Save.Enabled)throw new Exception("Settings lost after save");
            using var tools=ToolPaths.Use(s);var video=Directory.GetFiles(s.OutputFolder,"*.mkv").Single();string raw=Path.Combine(s.OutputFolder,"decoded.bgra");var decode=Task.Run(()=>RecordingSession.RunFfmpeg(["-v","error","-i",video,"-frames:v","1","-pix_fmt","bgra","-f","rawvideo",raw],15)).GetAwaiter().GetResult();if(decode.Code!=0||new FileInfo(raw).Length!=160*160*4)throw new Exception("Real saved frame invalid "+decode.Log);dialog.Close();Pump();main.Close();
        });
    }
    sealed class ScreenFixture:DirectRecordingSession.IFrameSource{public int Read(byte[] pixels){Array.Fill(pixels,(byte)80);return 1;}public void MoveTo(Point p){}public void Dispose(){}}
    sealed class Session:IRecordingSession
    {
        public bool Active{get;private set;}public bool Paused{get;private set;}public bool Finalizing{get;private set;}public int Frames=>1;public TimeSpan Elapsed=>TimeSpan.FromMilliseconds(40);
        public event Action<string>? Message;public event Action<bool,string>? Completed;
        public void Start(){Active=true;Message?.Invoke("Recording test fixture");}public void Stop(){Active=false;Finalizing=true;}public void Finish(){Active=false;Finalizing=false;Completed?.Invoke(true,"Fixture output");}public void TogglePause()=>Paused=!Paused;public void MoveArea(Rectangle area){}public void Dispose(){}
    }
}
