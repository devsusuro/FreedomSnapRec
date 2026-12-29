using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class InputStabilityTests
{
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,F)!.GetValue(o)!;
    static object? Call(object o,string name,params object[] args)=>o.GetType().GetMethod(name,F,null,args.Select(a=>a.GetType()).ToArray(),null)!.Invoke(o,args);
    static void Set(object o,string name,object value)=>o.GetType().GetField(name,F)!.SetValue(o,value);
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int message,IntPtr w,IntPtr l);
    sealed class FixtureSession:IRecordingSession
    {
        public bool Active{get;private set;}
        public bool Disposed{get;private set;}
        public bool Paused=>false;
        public bool Finalizing=>false;
        public int Frames=>1;
        public TimeSpan Elapsed=>TimeSpan.Zero;
        public event Action<string>? Message{add{}remove{}}
        public event Action<bool,string>? Completed;
        public void Start()=>Active=true;
        public void Stop(){Active=false;Completed?.Invoke(true,"");}
        public void TogglePause(){}
        public void MoveArea(Rectangle area){}
        public void Dispose(){Active=false;Disposed=true;}
    }
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"input-stability-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name)=>new(Path.Combine(root,name+".ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",DrawingToggleKey="",WebcamPreviewKey="",MousePreviewKey="",OutputFolder=root,UseRecordingCountdown=false};
        MainForm CreateMain(Settings s)
        {
            var form=new MainForm(s,preview:true);
            form.RecordingSessionFactory=_=>new FixtureSession();
            return form;
        }
        Check("Directly disposing a form releases an active recording and stops its status timer",()=>
        {
            using var main=CreateMain(Config("dispose-active"));
            var recording=new FixtureSession();recording.Start();Set(main,"session",recording);
            var timer=Field<System.Windows.Forms.Timer>(main,"timer");
            main.Dispose();
            if(!recording.Disposed||recording.Active||timer.Enabled)throw new Exception("Recording or timer survived disposal");
        });
        Check("Default overlap mode and drawing key, persistence, legacy migration and cleared-key preservation",()=>
        {
            var path=Path.Combine(root,"defaults.ini");var s=new Settings(path);if(!s.AllowOverlappingHotkeys||s.DrawingToggleKey!=""||s.LocalDrawingToggleKey!="F8")throw new Exception("Defaults");s.AllowOverlappingHotkeys=false;s.DrawingToggleKey="";s.Save();var read=new Settings(path);if(read.AllowOverlappingHotkeys||read.DrawingToggleKey!="")throw new Exception("Explicit clear persistence");var old=Path.Combine(root,"legacy.ini");File.WriteAllText(old,"[Recorder]\nDrawingToggleKey=\n");if(new Settings(old).DrawingToggleKey!=""||new Settings(old).LocalDrawingToggleKey!="F8")throw new Exception("Migration");
        });
        Check("Native keyboard observer exact modifiers, no repeat, suppression, epoch and Esc key-up ownership",()=>
        {
            var fired=new List<(int,int)>();using var hook=GlobalKeyObserver.ForSimulation((id,epoch)=>fired.Add((id,epoch)));hook.Configure([new(3,(uint)Keys.F24,23)],7);
            if(hook.Process((uint)Keys.F24,true,2)||fired.Count!=0)throw new Exception("Wrong modifiers");hook.Process((uint)Keys.F24,false,2);if(!hook.Process((uint)Keys.F24,true,3)||fired.Single()!=(23,7))throw new Exception("Shortcut not consumed");hook.Process((uint)Keys.F24,true,3);if(fired.Count!=1)throw new Exception("Repeat");hook.Process((uint)Keys.F24,false,3);hook.Configure([],8);hook.Process((uint)Keys.F24,true,3);if(fired.Count!=1)throw new Exception("Suspension");hook.EscapeEnabled=true;if(!hook.Process(27,true,0)||fired[^1]!=(-1,8))throw new Exception("Esc");hook.EscapeEnabled=false;if(!hook.Process(27,true,0)||!hook.Process(27,false,0))throw new Exception("Esc release leaked");if(hook.Process(27,true,0))throw new Exception("Pointer Esc stolen");hook.Process(27,false,0);
        });
        Check("Occupied external shortcut: overlap mode never registers/notifies, normal mode warns, internal duplicates still notify",()=>
        {
            var s=Config("registration");s.PassGlobalHotkeys=false;s.StartKey="Ctrl+Alt+Shift+F23";using var main=CreateMain(s);main.ShowInTaskbar=false;main.Show();Application.DoEvents();int registrations=0,notices=0;main.RegisterHotkey=(_,_,_,_)=>{registrations++;return false;};main.HotkeyFailureNotice=_=>notices++;main.UseSimulatedKeyObserver();Set(main,"preview",false);Call(main,"RegisterKeys");var inputs=Field<Dictionary<string,Control>>(main,"inputs");if(registrations!=0||notices!=0||inputs["StartKey"].BackColor==Color.FromArgb(255,158,62))throw new Exception("Overlap conflict warning");
            ((CheckBox)inputs["AllowOverlappingHotkeys"]).Checked=false;if(registrations==0||notices!=1)throw new Exception("Normal mode warning missing");((CheckBox)inputs["AllowOverlappingHotkeys"]).Checked=true;if(inputs["StartKey"].BackColor==Color.FromArgb(255,158,62))throw new Exception("Failure color retained");main.CommitShortcut("DrawingToggleKey",s.StartKey);int replaced=0;main.ShortcutNotice=_=>replaced++;Call(main,"ShowShortcutNotice");if(s.StartKey!="Ctrl+Alt+Shift+F23"||s.DrawingToggleKey!=""||replaced!=1)throw new Exception("Internal duplicate notice missing");main.CommitShortcut("DrawingToggleKey","Ctrl+Alt+Shift+F24");if(s.DrawingToggleKey!="Ctrl+Alt+Shift+F24")throw new Exception("Drawing fixture assignment failed");Call(main,"RegisterKeys");using(var reservation=new Form())
            {
                _=reservation.Handle;if(!Native.RegisterHotKey(reservation.Handle,600,0x4007,(uint)Keys.F24))throw new Exception("Conflict fixture registration");
                try{var observer=Field<GlobalKeyObserver>(main,"keyObserver");bool before=s.DrawingEnabled;if(!observer.Process((uint)Keys.F24,true,7))throw new Exception("Global shortcut leaked");Application.DoEvents();if(s.DrawingEnabled==before)throw new Exception("Observed message did not toggle drawing while externally reserved");observer.Process((uint)Keys.F24,false,7);observer.Process((uint)Keys.F24,true,7);Application.DoEvents();observer.Process((uint)Keys.F24,false,7);if(s.DrawingEnabled!=before)throw new Exception("Second observed event");if(Field<IRecordingSession?>(main,"session") is not null)throw new Exception("Drawing fixture unexpectedly started recording");}
                finally{Native.UnregisterHotKey(reservation.Handle,600);}
            }
            Set(main,"preview",true);main.Close();
        });
        Check("Drawing popup close stress, inactive tooltips, native click barrier and Escape to pointer",()=>
        {
            var s=Config("drawing");s.DrawingEnabled=true;s.Drawing.SetEnabled(true);using var main=CreateMain(s);var c=Field<DrawingController>(main,"drawingController");var capture=new Rectangle(100,120,600,448);c.Select(DrawingTool.Pencil);c.Update(capture,true);using var foreign=new Form{ShowInTaskbar=false,TopMost=true,StartPosition=FormStartPosition.Manual,Bounds=new(140,180,180,120)};foreign.Controls.Add(new Button{Dock=DockStyle.Fill});foreign.Show();foreign.Activate();Application.DoEvents();var active=GetForegroundWindow();c.Update(capture,true);
            foreach(var p in new[]{new Point(105,125),new(400,400),new(695,560)})if(WindowFromPoint(p)!=c.Input.Handle)throw new Exception("Click leaked at "+p);
            if(SendMessage(c.Input.Handle,0x21,IntPtr.Zero,IntPtr.Zero)!=(IntPtr)3||SendMessage(c.Input.Handle,0x84,IntPtr.Zero,IntPtr.Zero)!=(IntPtr)1||GetForegroundWindow()!=active)throw new Exception("Activation/hittest");
            var toolButton=c.Toolbar.Buttons[DrawingTool.Pencil];if(WindowFromPoint(toolButton.PointToScreen(new Point(toolButton.Width/2,toolButton.Height/2)))!=toolButton.Handle)throw new Exception("Toolbar hover/click blocked");
            var hint=Field<ToolTip>(c.Toolbar,"hint");Call(c.Toolbar.Buttons[DrawingTool.Pencil],"OnMouseEnter",EventArgs.Empty);Application.DoEvents();if(!hint.ShowAlways||string.IsNullOrWhiteSpace(hint.GetToolTip(toolButton))||!Field<System.Windows.Forms.Timer>(c.Toolbar,"hintDelayTimer").Enabled)throw new Exception("Inactive tooltip was not scheduled");c.Toolbar.HideHint();
            for(int i=0;i<25;i++){Call(c.Toolbar,"ShowValue",DrawingTool.Width);Application.DoEvents();c.Update(capture,true);var popup=c.Toolbar.ValuePopup!;if(!c.Input.Visible||c.InputSuspended||!popup.Visible)throw new Exception("Popup stopped drawing");popup.Close();Application.DoEvents();c.Update(capture,true);Application.DoEvents();if(!c.Toolbar.Visible||!c.Input.Visible||c.InputSuspended||c.Toolbar.IsDisposed)throw new Exception("Toolbar/input lost on close "+i);}
            main.UseSimulatedKeyObserver();Set(main,"preview",false);Call(main,"RefreshDrawingEscape");int epoch=Field<int>(main,"keyEpoch");Call(main,"HandleObservedKey",-1,epoch-1);if(c.Tool==DrawingTool.Pointer)throw new Exception("Stale hook event");Call(main,"HandleObservedKey",-1,epoch);if(c.Tool!=DrawingTool.Pointer||c.Input.Visible)throw new Exception("Esc did not restore pointer");Set(main,"preview",true);c.Update(capture,false);foreign.Close();
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": recording reset header, regular shortcut label, checkbox order and number popup controls",()=>
        {
            L.Load(code);var s=Config(code);s.Language=code;using var main=CreateMain(s);main.ShowInTaskbar=false;main.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(main,"inputs");if(inputs["AllowOverlappingHotkeys"].Parent!.Top>=inputs["StartKey"].Parent!.Top)throw new Exception("Checkbox placement");using(var shortcuts=main.CreateTargetShortcutDialog()){shortcuts.Show(main);Application.DoEvents();var title=inputs["DrawingToggleKey"].Parent!.Controls.OfType<Label>().Single();if(title is SuffixBoldLabel||title.Font.Bold)throw new Exception("Shortcut label must use regular text");using var picture=new Bitmap(shortcuts.Width,shortcuts.Height);shortcuts.DrawToBitmap(picture,new Rectangle(Point.Empty,picture.Size));picture.Save(Path.Combine(root,code+"-target-hotkeys.png"));shortcuts.Close();}
            using var settings=new EncoderSettingsForm(s);settings.ShowInTaskbar=false;settings.Show();Application.DoEvents();var reset=settings.Controls.Find("resetAllSettings",true).Single();if(reset.Parent is not Control header||header.Name!="resetSettingsHeader"||!header.ClientRectangle.Contains(reset.Bounds))throw new Exception("Reset placement");using(var image=new Bitmap(settings.Width,settings.Height)){settings.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(Path.Combine(root,code+"-recording-settings.png"));}settings.Close();
            var c=Field<DrawingController>(main,"drawingController");c.Document.SetEnabled(true);c.Select(DrawingTool.Number);c.Update(new(100,100,600,448),true);Call(c.Toolbar,"ShowValue",DrawingTool.Width);Application.DoEvents();var popup=c.Toolbar.ValuePopup!;var panel=popup.Items.OfType<ToolStripControlHost>().Single().Control;if(panel.Controls.Find("numberTransparent",true).Length!=0||panel.Controls.Find("numberShowBorder",true).Length!=0||panel.Controls.Find("numberBorderColor",true).Length!=1)throw new Exception("Obsolete number controls");foreach(string name in new[]{"numberTextColorPreview","numberFillColorPreview","numberBorderColorPreview"})if(panel.Controls.Find(name,true).Single().Width<20)throw new Exception("Missing color preview");if(!Screen.FromControl(c.Toolbar).WorkingArea.Contains(popup.Bounds))throw new Exception("Popup hidden by taskbar");using(var image=new Bitmap(panel.Width,panel.Height)){panel.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(Path.Combine(root,code+"-number-options.png"));}popup.Close();Application.DoEvents();c.Update(new(100,100,600,448),false);main.Close();
        });
        Check("Defaults reset keeps profile identity, recordings/documents and reloads default settings",()=>
        {
            var s=Config("reset");string file=Path.Combine(root,"user-recording.mp4"),document=Path.Combine(root,"_user-note.txt");File.WriteAllText(file,"recording fixture");File.WriteAllText(document,"user document");s.Quality=10;s.OutputFolder=root;s.Language="en-US";s.Presets["test"]=new(10,10,100,100);s.SaveAreasOnly();s.AllowOverlappingHotkeys=false;s.Drawing.SetEnabled(true);s.Drawing.Commit(new(DrawingTool.Line,[new(.1f,.1f),new(.2f,.2f)],new(Color.Red.ToArgb())));s.Save();string path=s.ConfigPath;s.ResetToDefaults();s.Save();var read=new Settings(path);if(s.ConfigPath!=path||read.Quality!=60||read.Language!="ko-KR"||!read.AllowOverlappingHotkeys||read.DrawingToggleKey!=""||read.LocalDrawingToggleKey!="F8"||(!read.Presets.TryGetValue("test",out var keptArea)||keptArea!=new Rectangle(10,10,100,100))||s.Drawing.Snapshot.Items.Length!=0||s.Drawing.Snapshot.Enabled)throw new Exception("Reset incomplete");if(File.ReadAllText(file)!="recording fixture"||File.ReadAllText(document)!="user document")throw new Exception("User files changed");
        });
        Check("Reset button closes settings, does not overwrite defaults on main close and permits reopening",()=>
        {
            var s=Config("reset-flow");s.Quality=12;s.WindowHeight=500;s.Language="en-US";s.Save();using var main=CreateMain(s);main.ShowInTaskbar=false;main.Show();Application.DoEvents();bool clicked=false;using var timer=new System.Windows.Forms.Timer{Interval=25};timer.Tick+=(_,_)=>{var dialog=Application.OpenForms.OfType<EncoderSettingsForm>().FirstOrDefault();if(dialog is null||clicked)return;clicked=true;dialog.ConfirmReset=()=>true;((Button)dialog.Controls.Find("resetAllSettings",true).Single()).PerformClick();};timer.Start();Call(main,"OpenAdvancedSettings",0);var end=DateTime.UtcNow.AddSeconds(3);while(!main.IsDisposed&&DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(5);}timer.Stop();Application.DoEvents();if(!clicked||!main.ResetRequested||!main.IsDisposed)throw new Exception("Reset flow did not close main");var read=new Settings(s.ConfigPath);if(read.Quality!=60||read.WindowHeight!=838||read.Language!="ko-KR")throw new Exception("Old UI overwrote reset");using var next=CreateMain(read);next.ShowInTaskbar=false;next.Show();Application.DoEvents();next.Close();
        });
        Check("Number border has independent color and shared text alpha; background alpha alone hides circle",()=>
        {
            var item=new DrawingItem(DrawingTool.Number,[new(.5f,.5f)],new(Color.Black.ToArgb(),Transparency:99),Number:1,NumberSize:60,NumberBorder:4,NumberBackgroundTransparency:100,NumberTextTransparency:0,NumberBorderColor:Color.Red.ToArgb());var doc=new DrawingDocument();doc.SetEnabled(true);doc.Commit(item);using var renderer=new DrawingFrameRenderer();var data=Enumerable.Repeat((byte)10,160*160*4).ToArray();renderer.Composite(data,new(160,160),doc.Snapshot);int edge=(80*160+109)*4;if(data[edge+2]<240||data[edge]>10)throw new Exception("Border color/alpha");doc.Commit(item with{NumberTextTransparency=100},0);data=Enumerable.Repeat((byte)10,data.Length).ToArray();renderer.Composite(data,new(160,160),doc.Snapshot);if(data.Any(v=>v!=10))throw new Exception("Text/border alpha not shared");doc.Commit(item with{NumberBorder=0,NumberBackgroundTransparency=50},0);data=Enumerable.Repeat((byte)10,data.Length).ToArray();renderer.Composite(data,new(160,160),doc.Snapshot);int sample=(90*160+65)*4;if(data[sample+2]!=132||data[sample]!=5)throw new Exception("Background alpha/default fill");
            var work=new Rectangle(-1920,0,1920,1040);var location=DrawingToolbar.OptionsLocation(new(-100,1020),new(300,500),work);if(location.Y!=480||location.X!=-300)throw new Exception("Working-area clamp");
        });
    }
}
