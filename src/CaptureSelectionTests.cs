using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class CaptureSelectionTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr handle,int message,IntPtr w,IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool ShowWindow(IntPtr handle,int command);
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr handle);
    // OpenForms includes a picker before ShowPassiveAsync has finished showing it.
    internal static void WhenPickerShown(MainForm main,Action<FrozenSelectionForm> act)
    {
        main.RegionPickerCreated=picker=>picker.Shown+=(_,_)=>picker.BeginInvoke((Action)(()=>{
            if(picker.IsDisposed)return;
            var before=Cursor.Position;
            try{act(picker);}
            finally{if(Cursor.Position!=before)Cursor.Position=before;}
        }));
    }
    static readonly BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    internal static void IsolateForegroundReads(MainForm main)
    {
        // The recording target poll uses the same delegate every 200 ms, even during a screenshot.
        // Stop it only on the dedicated test form so we count every read by the screenshot command.
        ((System.Windows.Forms.Timer)typeof(MainForm).GetField("targetTimer",Flags)!.GetValue(main)!).Stop();
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action)
        {
            var startedUtc=DateTimeOffset.UtcNow;
            try{action();results.Add(new{name,passed=true,startedUtc,endedUtc=DateTimeOffset.UtcNow});}
            catch(Exception e)
            {
                Environment.ExitCode=1;
                results.Add(new{name,passed=false,startedUtc,endedUtc=DateTimeOffset.UtcNow,error=e.ToString()});
            }
            File.WriteAllText(Path.Combine(directory,"capture-selection-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        }
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",ScreenshotDateFormat="None",OutputFolder=Path.Combine(directory,name)};
        byte[] Pixels(Size size){var data=new byte[size.Width*size.Height*4];for(int y=0;y<size.Height;y++)for(int x=0;x<size.Width;x++){int i=(y*size.Width+x)*4;data[i]=(byte)x;data[i+1]=(byte)y;data[i+2]=201;data[i+3]=255;}return data;}
        Check("Frozen source / negative monitor origin / exact crop / PNG pixels / no overlays in output",()=>
        {
            var size=new Size(320,240);using var frozen=new FrozenDesktop(new Rectangle(-200,-100,size.Width,size.Height),Pixels(size));
            if(frozen.ColorAt(new Point(-180,-70)).ToArgb()!=Color.FromArgb(201,30,20).ToArgb())throw new Exception("Pixel coordinates");
            var selected=new Rectangle(-180,-70,19,17);var data=frozen.Crop(selected);var s=Config("crop");var request=new ScreenshotRequest(selected,IntPtr.Zero,"",false,s.OutputFolder,"PNG",90,444,0,"scr_","None",3);
            var path=ScreenshotService.Save(request,data);using var saved=new Bitmap(path);if(saved.Size!=selected.Size||saved.GetPixel(0,0).ToArgb()!=Color.FromArgb(201,30,20).ToArgb()||saved.GetPixel(18,16).ToArgb()!=Color.FromArgb(201,46,38).ToArgb())throw new Exception("Crop/PNG mismatch");
        });
        Check("Queued Enter, arrow, Space use event coordinates and preserve keyboard correction",()=>
        {
            var bounds=new Rectangle(-320,-240,320,240);
            using var desktop=new FrozenDesktop(bounds,Pixels(bounds.Size));
            using var picker=new FrozenSelectionForm(desktop,Config("queued"),false);
            var start=new Point(-300,-210);
            picker.SetPointer(start);
            typeof(FrozenSelectionForm).GetField("mousePosition",Flags)!.SetValue(picker,start);
            var queue=new System.Collections.Concurrent.ConcurrentQueue<RegionInputPacket>();
            queue.Enqueue(new(Keys.Enter,true,MouseButtons.None,start,1000));
            queue.Enqueue(new(Keys.Enter,false,MouseButtons.None,default,1001));
            queue.Enqueue(new(Keys.Right,true,MouseButtons.None,start,1002));
            queue.Enqueue(new(Keys.Right,false,MouseButtons.None,default,1003));
            queue.Enqueue(new(Keys.Space,true,MouseButtons.None,start+new Size(11,10),1004));
            picker.DrainCapturedInput(queue);
            if(picker.SelectedArea!=new Rectangle(start,new Size(13,11)))throw new Exception("Queued coordinates "+picker.SelectedArea);
        });
        Check("Only an owned exact desktop may share its save buffer",()=>
        {
            var bounds=new Rectangle(-50,20,40,30);
            var input=Pixels(bounds.Size);
            using var desktop=new FrozenDesktop(bounds,input);
            var borrowed=desktop.PixelsForSave(bounds,false);
            var part=desktop.PixelsForSave(new Rectangle(-49,20,39,30),true);
            if(!ReferenceEquals(desktop.PixelsForSave(bounds,true),input)||ReferenceEquals(borrowed,input)
                ||!input.AsSpan().SequenceEqual(borrowed)||part.Length!=39*30*4||part[0]!=1)throw new Exception("Save ownership");
        });
        Check("None timestamp / first missing sequence / 1000 minimum width / INI roundtrip",()=>
        {
            var s=Config("names");Directory.CreateDirectory(s.OutputFolder);File.WriteAllText(Path.Combine(s.OutputFolder,"scr_001.png"),"one");File.WriteAllText(Path.Combine(s.OutputFolder,"scr_003.png"),"three");
            using var lease=OutputNames.Reserve(s.OutputFolder,"scr_","None",3,".png");if(Path.GetFileName(lease.Path)!="scr_002.png"||OutputNames.Base("scr_","None",3,DateTime.Now,1000)!="scr_1000")throw new Exception("Sequence");
            s.RecordingDateFormat="None";s.RegionScreenshotKey="Alt+4";s.ClientScreenshotKey="Ctrl+Shift+F";s.CaptureLockXKey="Z";s.Save();var read=new Settings(s.ConfigPath);if(read.RecordingDateFormat!="None"||read.ScreenshotDateFormat!="None"||read.RegionScreenshotKey!="Alt+4"||read.ClientScreenshotKey!="Ctrl+Shift+F"||read.CaptureLockXKey!="Z")throw new Exception("Persistence");
            var legacy=Path.Combine(directory,"legacy-hotkeys.ini");
            File.WriteAllText(legacy,"[Recorder]\nStartKey=Ctrl+Shift+F\nPauseKey=Ctrl+Shift+C\n");
            var ignored=new Settings(legacy);var defaults=new Settings(Path.Combine(directory,"fresh-defaults.ini"));
            if(ignored.StartKey!=defaults.StartKey||ignored.PauseKey!=defaults.PauseKey||
               ignored.RegionScreenshotKey!=defaults.RegionScreenshotKey||ignored.ClientScreenshotKey!=defaults.ClientScreenshotKey)
                throw new Exception("Recorder section changed shortcuts");
            File.AppendAllText(legacy,"[Hotkeys]\nStartKey=Ctrl+Shift+F\nPauseKey=Ctrl+Shift+C\nRegionScreenshotKey=\nClientScreenshotKey=\n");
            var current=new Settings(legacy);
            if(current.StartKey!="Ctrl+Shift+F"||current.PauseKey!="Ctrl+Shift+C"||current.RegionScreenshotKey!=""||current.ClientScreenshotKey!="")
                throw new Exception("Hotkeys section assignments or clears lost");
        });
        Check("Pointer locks / corners / immediate 1 pixel / 200ms first repeat / time-based repetition / cancel",()=>
        {
            using var frozen=new FrozenDesktop(new Rectangle(0,0,320,240),Pixels(new Size(320,240)));var s=Config("keys");using var picker=new FrozenSelectionForm(frozen,s,false);
            long now=0;picker.MotionClock=()=>now;picker.SetPointer(new Point(50,60));picker.HandleKey(Keys.X);picker.SetPointer(new Point(80,90));if(picker.Selection!=Rectangle.Empty)throw new Exception("Unexpected selection");
            picker.HandleKey(Keys.Enter);picker.HandleKey(Keys.X);picker.HandleKey(Keys.Right);
            var timer=(System.Windows.Forms.Timer)typeof(FrozenSelectionForm).GetField("repeat",Flags)!.GetValue(picker)!;if(timer.Interval!=200)throw new Exception("Initial repeat");
            picker.HandleKey(Keys.Right);if(picker.Selection.Width!=2||picker.Selection.Height!=1)throw new Exception("Repeated OS key moved twice / X lock");
            now=200;typeof(System.Windows.Forms.Timer).GetMethod("OnTick",Flags)!.Invoke(timer,new object[]{EventArgs.Empty});if(timer.Enabled||picker.Selection.Width!=3)throw new Exception("Initial timer must stop after first repeat");
            now=210;picker.SynchronizeMotion(now);if(picker.Selection.Width!=4)throw new Exception("Time-based repetition must stay one pixel");
            typeof(FrozenSelectionForm).GetMethod("OnKeyUp",Flags)!.Invoke(picker,new object[]{new KeyEventArgs(Keys.Right)});if(timer.Enabled)throw new Exception("Timer not stopped");
            picker.HandleKey(Keys.Y);picker.SetPointer(new Point(100,200));if(picker.Selection.Height!=1)throw new Exception("Y lock");picker.HandleKey(Keys.Escape);if(picker.DialogResult!=DialogResult.Cancel||picker.SelectedArea!=Rectangle.Empty)throw new Exception("Cancel");
        });
        Check("Copy decimal RGB and cancel restores clipboard / no file",()=>
        {
            var clipboard=Clipboard.GetDataObject();try{using var frozen=new FrozenDesktop(new Rectangle(0,0,320,240),Pixels(new Size(320,240)));using var picker=new FrozenSelectionForm(frozen,Config("copy"),false);picker.SetPointer(new Point(20,30));picker.HandleKey(Keys.C);if(Clipboard.GetText()!="201, 30, 20"||!picker.CopiedColor||picker.DialogResult!=DialogResult.Cancel)throw new Exception("Copy/cancel");}finally{if(clipboard!=null)Clipboard.SetDataObject(clipboard,true);else Clipboard.Clear();}
        });
        Check("Existing rectangle keys: 1 pixel / repeat 200 then 10 / Shift resizing",()=>
        {
            using var area=new AreaForm(new Rectangle(100,150,600,448));
            void Key(string method,Keys key)=>typeof(AreaForm).GetMethod(method,Flags)!.Invoke(area,new object[]{new KeyEventArgs(key)});
            Key("OnKeyDown",Keys.Right);if(area.CaptureArea.X!=101)throw new Exception("First movement");var timer=(System.Windows.Forms.Timer)typeof(AreaForm).GetField("moveTimer",Flags)!.GetValue(area)!;if(timer.Interval!=200)throw new Exception("First delay");
            typeof(System.Windows.Forms.Timer).GetMethod("OnTick",Flags)!.Invoke(timer,new object[]{EventArgs.Empty});if(area.CaptureArea.X!=102||timer.Interval!=10)throw new Exception("Later delay");Key("OnKeyUp",Keys.Right);
            Key("OnKeyDown",Keys.Shift|Keys.Right);if(area.CaptureArea.Width!=601)throw new Exception("Shift resize");Key("OnKeyUp",Keys.Right);
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check("Current tabs / localized None / no initial selection / all help / render "+code,()=>
        {
            L.Load(code);using var dialog=new EncoderSettingsForm(Config("tabs-"+code));dialog.Show();Application.DoEvents();
            var tabs=new[]{"tabs.recording","tabs.screenshot","tabs.webcam","tabs.mouse","tabs.text","fps.title","tabs.drawing","tabs.names","tabs.tools","tabs.appearance","tabs.other"};
            if(!dialog.Tabs.TabPages.Cast<TabPage>().Select(p=>p.Text).SequenceEqual(tabs.Select(id=>L.T(id)))||dialog.ScreenshotQuality.ContainsFocus)
                throw new Exception("Tabs/focus");
            dialog.Tabs.SelectedTab=(TabPage)dialog.Pages[2].Parent!;Application.DoEvents();
            dialog.ScreenshotDateFormat.SelectedItem="None";
            if(!dialog.CollisionOnly.Checked||!dialog.ScreenshotNamePreview.Text.Contains("scr.png")||dialog.ScreenshotDateFormat.Text!=L.T("names.none"))
            {
                var date=dialog.ScreenshotDateFormat;
                throw new Exception($"Localized None: {date.Text}, {dialog.ScreenshotNamePreview.Text}, item={date.SelectedItem}, "+
                    $"index={date.SelectedIndex}, label={date.GetItemText(date.SelectedItem)}, created={date.IsHandleCreated}, "+
                    $"tab={dialog.Tabs.SelectedIndex}, collisionOnly={dialog.CollisionOnly.Checked}, state={dialog.WindowState}, "+
                    $"focused={dialog.ContainsFocus}, modifiers={Control.ModifierKeys}");
            }
            dialog.CollisionOnly.Checked=false;
            if(!dialog.ScreenshotNamePreview.Text.Contains("scr_001.png"))throw new Exception("Numbered screenshot preview");
            foreach(int i in new[]{0,1,7,8}){dialog.Tabs.SelectedIndex=i;Application.DoEvents();using var image=new Bitmap(dialog.Width,dialog.Height);dialog.DrawToBitmap(image,new Rectangle(Point.Empty,dialog.Size));image.Save(Path.Combine(directory,code+"-tab"+i+".png"));}
            foreach(string topic in new[]{"client_screenshot","active_window_screenshot"})if(File.Exists(Path.Combine(L.DirectoryPath,topic+".md")))throw new Exception("Obsolete capture shortcut help remains");
            if(dialog.Pages[1].Controls.OfType<FlowLayoutPanel>().SelectMany(r=>r.Controls.OfType<HotkeyBox>()).Any())throw new Exception("Shortcuts still in advanced settings");dialog.Close();
            using var frozen=new FrozenDesktop(new Rectangle(0,0,640,480),Pixels(new Size(640,480)));using var picker=new FrozenSelectionForm(frozen,Config("render"),false);picker.SetPointer(new Point(150,90));using var overlay=new Bitmap(640,480);picker.DrawToBitmap(overlay,new Rectangle(0,0,640,480));overlay.Save(Path.Combine(directory,code+"-picker.png"));
        });
        Check("WM_HOTKEY region route / frozen selected pixels / active target preserved / cancel no file",()=>
        {
            L.Load("ko-KR");var s=Config("route");s.CaptureTarget="Rectangle";var original=s.Area;
            using var main=new MainForm(s,preview:true);main.Show();Application.DoEvents();main.FrozenFrameSource=r=>Pixels(r.Size);
            bool accept=true,handled=false;
            WhenPickerShown(main,picker=>{
                handled=true;
                var origin=SystemInformation.VirtualScreen.Location+new Size(20,30);picker.SetPointer(origin);
                if(accept){picker.HandleKey(Keys.Enter);picker.SetPointer(origin+new Size(12,10));picker.HandleKey(Keys.Enter);}else picker.HandleKey(Keys.Escape);
            });
            void Capture(){handled=false;SendMessage(main.Handle,0x312,(IntPtr)5,IntPtr.Zero);var deadline=DateTime.UtcNow.AddSeconds(15);while(main.ScreenshotTask?.IsCompleted!=true&&DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(10);}if(!handled||main.ScreenshotTask?.IsCompleted!=true)throw new Exception("Picker routing/timeout");main.ScreenshotTask.GetAwaiter().GetResult();}
            Capture();var files=Directory.GetFiles(s.OutputFolder,"*.png");if(files.Length!=1)throw new Exception("No region file");using(var image=new Bitmap(files[0]))if(image.Size!=new Size(13,11)||image.GetPixel(0,0).ToArgb()!=Color.FromArgb(201,30,20).ToArgb())throw new Exception("Wrong selected pixels");
            accept=false;Capture();if(Directory.GetFiles(s.OutputFolder,"*.png").Length!=1||s.Area!=original||s.CaptureTarget!="Rectangle")throw new Exception("Cancel changed target/files");main.Close();
        });
        Check("Window contents: exact standard client dimensions and color / no title or borders",()=>
        {
            L.Load("ko-KR");using var window=new Form{Text="Client capture fixture",StartPosition=FormStartPosition.Manual,Location=Screen.PrimaryScreen!.WorkingArea.Location+new Size(100,100),ClientSize=new Size(220,140),BackColor=Color.FromArgb(70,125,190)};
            window.Show();ShowWindow(window.Handle,5);window.Refresh();Application.DoEvents();Thread.Sleep(120);Application.DoEvents();bool gotWhole=WindowCapture.TryBounds(window.Handle,out var whole),gotClient=WindowCapture.TryClientBounds(window.Handle,out var client);if(!gotWhole||!gotClient||client.Size!=window.ClientSize||whole==client)throw new Exception($"Client bounds: whole={whole} ({gotWhole}), client={client} ({gotClient}), expected={window.ClientSize}, visible={window.Visible}, bounds={window.Bounds}, state={window.WindowState}");
            var request=new ScreenshotRequest(whole,window.Handle,"WindowsGraphicsCapture",false,Path.Combine(directory,"client"),"PNG",90,444,Environment.ProcessId,"scr_","None",3)
                {ClientCrop=ScreenshotService.RelativeClient(whole,client)};
            var frame=ScreenshotService.ReadFrame(request);
            var crop=ScreenshotService.Crop(frame,whole.Size,request.ClientCrop.Value);
            string path=ScreenshotService.Save(request with{Area=client,ClientCrop=null},crop);using var image=new Bitmap(path);if(image.Size!=window.ClientSize||image.GetPixel(10,10).ToArgb()!=window.BackColor.ToArgb()||image.GetPixel(210,130).ToArgb()!=window.BackColor.ToArgb())throw new Exception("Native capture/client crop");window.Close();
        });
        Check("WM_HOTKEY client route / selected HWND / standard borders removed / existing rectangle unchanged",()=>
        {
            L.Load("ko-KR");var screen=Screen.PrimaryScreen!.WorkingArea;
            using var target=new Form{Text="Client hotkey fixture",StartPosition=FormStartPosition.Manual,Location=new Point(screen.Right-320,screen.Top+100),ClientSize=new Size(220,140),TopMost=true,BackColor=Color.FromArgb(31,91,181)};
            target.Show();ShowWindow(target.Handle,5);target.Refresh();Application.DoEvents();Thread.Sleep(150);Application.DoEvents();
            var s=Config("client-route");var original=s.Area;using var main=new MainForm(s,preview:true);main.Show();Application.DoEvents();main.FrozenFrameSource=r=>Pixels(r.Size);
            main.FrozenFrameSource=_=>throw new Exception("Client capture must not freeze desktop");
            target.Activate();SetForegroundWindow(target.Handle);Application.DoEvents();
            var foreground=WindowCapture.GetForegroundWindow();
            File.WriteAllText(Path.Combine(directory,"foreground-access.json"),JsonSerializer.Serialize(new{passed=foreground==target.Handle,actual=foreground.ToInt64(),expected=target.Handle.ToInt64()}));
            IsolateForegroundReads(main);
            int foregroundReads=0;main.ForegroundWindowSource=()=>{foregroundReads++;return target.Handle;};
            SendMessage(main.Handle,0x312,(IntPtr)6,IntPtr.Zero);var deadline=DateTime.UtcNow.AddSeconds(15);while(main.ScreenshotTask?.IsCompleted!=true&&DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(10);}if(main.ScreenshotTask?.IsCompleted!=true||Application.OpenForms.OfType<FrozenSelectionForm>().Any())throw new Exception("Client immediate routing");main.ScreenshotTask.GetAwaiter().GetResult();if(foregroundReads!=1)throw new Exception("Foreground read more than once");
            var files=Directory.GetFiles(s.OutputFolder,"*.png");if(files.Length!=1||s.Area!=original||s.CaptureTarget!="Rectangle")throw new Exception("Target changed");using var image=new Bitmap(files[0]);if(image.Size!=target.ClientSize||image.GetPixel(10,10).ToArgb()!=target.BackColor.ToArgb())throw new Exception("Client image");main.Close();target.Close();
        });
        Check("Duplicate shortcuts preserve existing assignments / reserved local keys rejected",()=>
        {
            var s=Config("duplicates");s.StartKey="Alt+2";using var main=new MainForm(s,preview:true);
            main.CommitShortcut("RegionScreenshotKey","Alt+2");
            if(s.StartKey!="Alt+2"||s.RegionScreenshotKey!="")throw new Exception("Duplicate changed assignment");
            try{main.CommitShortcut("CaptureLockXKey","Left");throw new Exception("Reserved accepted");}catch(ArgumentException){}if(s.CaptureLockXKey!="X")throw new Exception("Reserved key changed settings");
        });
        // Desktop access varies in automated sessions; keep this live diagnostic separate from deterministic checks.
        using(var target=new Form{Text="Frozen desktop fixture",FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(Screen.PrimaryScreen!.Bounds.Left+200,Screen.PrimaryScreen.Bounds.Top+200,180,120),BackColor=Color.FromArgb(50,100,150),TopMost=true})
        {
            try
            {
                target.Show();ShowWindow(target.Handle,5);target.Refresh();Application.DoEvents();Thread.Sleep(200);Application.DoEvents();
                var bytes=ScreenshotService.SnapshotDesktop(target.Bounds);using var frozen=new FrozenDesktop(target.Bounds,bytes);var color=frozen.ColorAt(target.Bounds.Location+new Size(90,60));
                frozen.Image.Save(Path.Combine(directory,"actual-frozen-desktop.png"));File.WriteAllText(Path.Combine(directory,"actual-frozen-desktop.json"),JsonSerializer.Serialize(new{passed=color.ToArgb()==target.BackColor.ToArgb(),color=color.ToString(),expected=target.BackColor.ToString()}));
            }
            catch(Exception error){File.WriteAllText(Path.Combine(directory,"actual-frozen-desktop.json"),JsonSerializer.Serialize(new{passed=false,error=error.ToString()}));}
            target.Close();
        }
        L.Load("ko-KR");
    }
}
