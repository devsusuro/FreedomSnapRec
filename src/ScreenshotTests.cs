using System.Reflection;
using System.Text.Json;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;

internal sealed class ScreenshotTestFiles
{
    static void Require(bool ok,string why){if(!ok)throw new IOException(why);}
    readonly HashSet<string> saved=new(StringComparer.OrdinalIgnoreCase);
    readonly string folder;
    public ScreenshotTestFiles(Settings settings,string root)
    {
        folder=Directory.CreateDirectory(Path.Combine(root,"ui-"+Guid.NewGuid().ToString("N"))).FullName;
        settings.OutputFolder=folder;
    }
    string[] Files()=>Directory.GetFiles(folder).Where(path=>Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png").ToArray();
    public void RequireUnchanged()=>Require(saved.SetEquals(Files()),"Unexpected change in saved screenshots");
    public void RequireNext(string format)
    {
        var files=Files();
        Require(files.Length==saved.Count+1&&saved.IsSubsetOf(files),$"Expected one new screenshot after {saved.Count}, found {files.Length} in total");
        string path=files.Single(p=>!saved.Contains(p));
        using var frame=new Bitmap(path);
        bool jpeg=format=="JPG";
        string extension=Path.GetExtension(path).ToLowerInvariant();
        Require(jpeg?extension is ".jpg" or ".jpeg":extension==".png","Wrong screenshot extension");
        var expected=jpeg?System.Drawing.Imaging.ImageFormat.Jpeg:System.Drawing.Imaging.ImageFormat.Png;
        Require(frame.RawFormat.Guid==expected.Guid&&frame.Width>0&&frame.Height>0,"Invalid screenshot format or dimensions");
        _=frame.GetPixel(frame.Width-1,frame.Height-1);
        saved.Add(path);
    }
}

internal static class ScreenshotTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr handle,int command);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,int message,IntPtr w,IntPtr l);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_test_screenshot_frames();
    static T Field<T>(MainForm f,string name)=>(T)typeof(MainForm).GetField(name,Flags)!.GetValue(f)!;
    static void Call(MainForm f,string name)=>typeof(MainForm).GetMethod(name,Flags)!.Invoke(f,null);
    static byte[] Pixels(int w,int h){var data=new byte[w*h*4];for(int y=0;y<h;y++)for(int x=0;x<w;x++){int i=(y*w+x)*4;data[i]=(byte)(x*7);data[i+1]=(byte)(y*11);data[i+2]=(byte)((x+y)*3);data[i+3]=0;}return data;}
    static void Pump(Task task){var deadline=DateTime.UtcNow.AddSeconds(12);while(!task.IsCompleted&&DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(10);}if(!task.IsCompleted)throw new TimeoutException("Screenshot did not complete.");task.GetAwaiter().GetResult();Application.DoEvents();}
    static byte[] JpegSampling(string path)
    {
        var data=File.ReadAllBytes(path);if(data[0]!=255||data[1]!=216)throw new Exception("JPEG signature");
        int at=2;while(at+4<data.Length){if(data[at++]!=255)throw new Exception("JPEG marker");while(data[at]==255)at++;int marker=data[at++];if(marker==217||marker==218)break;int length=data[at]*256+data[at+1];
            if(marker==192||marker==194){int n=data[at+7];return Enumerable.Range(0,n).Select(i=>data[at+9+i*3]).ToArray();}at+=length;}
        throw new Exception("No JPEG frame header");
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{L.Load("ko-KR");action();results.Add(new{name,passed=true});}catch(Exception e){Environment.ExitCode=1;results.Add(new{name,passed=false,error=e.ToString()});}finally{L.Load("ko-KR");}File.WriteAllText(Path.Combine(directory,"screenshot-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",OutputFolder=Path.Combine(directory,"captures",name)};
        void Snapshot(Form form,string name){Application.DoEvents();using var image=new Bitmap(form.Width,form.Height);form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(directory,name+".png"));}
        Check("DXGI first pointer-only frame ignored / cached desktop retained / real black accepted",()=>
        {
            int hr=rr_test_screenshot_frames();if(hr!=0)throw new Exception($"Native screenshot regression 0x{hr:X8}");
        });
        Check("Default scr names / parallel collision / existing image and partial preserved / 1000 continuation",()=>
        {
            var r=new ScreenshotRequest(new Rectangle(0,0,16,16),IntPtr.Zero,"",false,Path.Combine(directory,"names"),"PNG",90,444);Directory.CreateDirectory(r.Folder);
            var now=new DateTime(2026,10,16,1,2,3,456);string prefix=Path.Combine(r.Folder,"scr261016_010203_");
            File.WriteAllText(prefix+"001.png","keep image");File.WriteAllText(prefix+"002.png.partial","keep reservation");
            var tasks=Enumerable.Range(0,8).Select(_=>Task.Run(()=>ScreenshotService.Save(r,Pixels(16,16),now))).ToArray();Task.WaitAll(tasks);
            var paths=tasks.Select(t=>t.Result).ToArray();if(paths.Distinct().Count()!=8||paths.Any(p=>!System.Text.RegularExpressions.Regex.IsMatch(p,@"_\d{3}\.png$")))throw new Exception("Collision/suffix");
            if(File.ReadAllText(prefix+"001.png")!="keep image"||File.ReadAllText(prefix+"002.png.partial")!="keep reservation")throw new Exception("Existing data changed");
            var later=now.AddSeconds(1);string next=Path.Combine(r.Folder,"scr261016_010204_");for(int i=1;i<=998;i++)File.WriteAllText(next+i.ToString("D3")+".png","");
            if(!ScreenshotService.Save(r,Pixels(16,16),later).EndsWith("_999.png"))throw new Exception("999 missing");
            if(!ScreenshotService.Save(r,Pixels(16,16),later).EndsWith("_1000.png"))throw new Exception("Number did not continue after 999");
        });
        Check("Screenshot flash / live recording colors restored / hidden overlay stays hidden",()=>
        {
            using var area=new AreaForm(new Rectangle(50,100,127,65));area.Show();Application.DoEvents();area.FlashScreenshot();if(area.BorderColor!=Color.Yellow)throw new Exception("No flash");
            if(((System.Windows.Forms.Timer)typeof(AreaForm).GetField("screenshotTimer",Flags)!.GetValue(area)!).Interval!=100)throw new Exception("Flash is not 100ms");
            area.Locked=true;area.Paused=true;var end=DateTime.UtcNow.AddMilliseconds(200);while(DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(10);}if(area.BorderColor!=Color.DarkOrange)throw new Exception("Current state not restored");
            area.FlashScreenshot();area.Hide();area.FlashScreenshot();if(area.Visible||area.BorderColor==Color.Yellow)throw new Exception("Hidden overlay flashed");area.Show();if(area.BorderColor!=Color.DarkOrange)throw new Exception("Stale flash");area.EndScreenshotFlash();area.Close();
        });
        Check("Actual selected-window PNG / other window in front / moved target / second monitor when present",()=>
        {
            var screen=Screen.AllScreens.Last();var bounds=new Rectangle(screen.Bounds.Left+80,screen.Bounds.Top+100,127,65);
            using var target=new Form{Text="Selected window fixture",FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Bounds=bounds,BackColor=Color.FromArgb(30,90,180)};
            target.Show();ShowWindow(target.Handle,5);target.Refresh();Application.DoEvents();Thread.Sleep(150);Application.DoEvents();using var cover=new Form{Text="Wrong foreground fixture",FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Bounds=target.Bounds,BackColor=Color.Red};cover.Show();cover.Activate();Application.DoEvents();
            var s=Config("window-real");s.CaptureTarget="Window";s.CaptureWindowHandle=target.Handle.ToInt64();s.CaptureWindowProcessId=Environment.ProcessId;
            void Capture()
            {
                var request=ScreenshotService.Prepare(s,new Rectangle(0,0,1920,1080),s.OutputFolder,false,"DesktopDuplication");
                var task=Task.Run(()=>ScreenshotService.Capture(request));Pump(task);using var image=new Bitmap(task.Result);
                var c=image.GetPixel(image.Width/2,image.Height/2);if(image.Size!=request.Area.Size||Math.Abs(c.R-30)>2||Math.Abs(c.G-90)>2||Math.Abs(c.B-180)>2)throw new Exception("Wrong window pixels "+c+" "+image.Size);
            }
            Capture();target.Left+=37;target.Top+=19;Application.DoEvents();Capture();target.Close();cover.Close();
        });
        Check("Window menu -> camera and hotkey retain selected HWND / switch windows / closed target cannot save monitor",()=>
        {
            var s=Config("window-route");var shots=new ScreenshotTestFiles(s,directory);using var first=new Form{Text="First window",FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(Screen.PrimaryScreen!.Bounds.Left+50,Screen.PrimaryScreen.Bounds.Top+100,173,121)};using var second=new Form{Text="Second window",FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(Screen.PrimaryScreen.Bounds.Left+250,Screen.PrimaryScreen.Bounds.Top+100,191,133)};first.Show();second.Show();
            using var form=new MainForm(s,preview:true);form.Show();Application.DoEvents();form.SelectDisplay(Screen.AllScreens.Last().DeviceName);
            IntPtr expected=IntPtr.Zero;int calls=0;
            form.ScreenshotFrameSource=r=>{if(r.Window!=expected||r.CaptureApi!="WindowsGraphicsCapture"||r.Area.Size==Screen.AllScreens.Last().Bounds.Size)throw new Exception("Monitor substituted");calls++;return Pixels(r.Area.Width,r.Area.Height);};
            void Select(Form target){target.Show();Application.DoEvents();if(!WindowCapture.TryBounds(target.Handle,out var bounds))throw new Exception("Fixture not capturable "+target.Text+" "+target.Visible+" "+target.Bounds);expected=target.Handle;form.SelectWindow(new CaptureWindow(target.Handle,target.Text,"fixture",Environment.ProcessId,bounds));}
            Select(first);Field<CameraButton>(form,"screenshot").PerformClick();Pump(form.ScreenshotTask!);shots.RequireNext(s.ScreenshotFormat);
            Select(second);SendMessage(form.Handle,0x312,(IntPtr)4,IntPtr.Zero);Pump(form.ScreenshotTask!);
            shots.RequireNext(s.ScreenshotFormat);second.Close();Field<CameraButton>(form,"screenshot").PerformClick();Pump(form.ScreenshotTask!);
            shots.RequireUnchanged();if(calls!=2)throw new Exception("Closed window capture fallback");form.Close();first.Close();
        });
        Check("Korean and English screenshot help and WGC heading",()=>
        {
            foreach(string code in new[]{"ko-KR","en-US"})
            {
                string root=Path.Combine(AppContext.BaseDirectory,"Languages",code);string capture=File.ReadAllText(Path.Combine(root,"capture_method.md"));string quality=File.ReadAllText(Path.Combine(root,"screenshot_quality.md"));
                if(!capture.Split('\n')[0].Contains("Windows Graphics Capture (WGC)")||!quality.Contains("1")||!quality.Contains("100")||!quality.Contains("PNG"))throw new Exception("Help "+code);
                L.Load(code);if(L.T("names.exhausted")=="names.exhausted")throw new Exception("Missing error translation");
            }
        });
        Check("Defaults Alt+1/Alt+2 / existing shortcut preserved / screenshot INI persistence",()=>
        {
            var path=Path.Combine(directory,"defaults.ini");var s=new Settings(path);if(s.StartKey!="Alt+1"||s.ScreenshotKey!="Alt+2"||s.ScreenshotFormat!="PNG"||s.ScreenshotQuality!=90||s.ScreenshotSubsampling!=444)throw new Exception("Defaults");
            File.WriteAllText(path,"[Hotkeys]\nStartKey=Ctrl+9\n");s=new Settings(path);if(s.StartKey!="Ctrl+9"||s.ScreenshotKey!="Alt+2")throw new Exception("Existing shortcut overwritten");
            s.ScreenshotKey="Ctrl+Alt+F8";s.ScreenshotFormat="JPG";s.ScreenshotQuality=73;s.ScreenshotSubsampling=420;s.Save();var read=new Settings(path);if(read.ScreenshotKey!="Ctrl+Alt+F8"||read.ScreenshotQuality!=73||read.ScreenshotFormat!="JPG"||read.ScreenshotSubsampling!=420)throw new Exception("INI");
        });
        Check("Opaque lossless PNG / odd dimensions / no interlace / unicode folder / no FFmpeg",()=>
        {
            var request=new ScreenshotRequest(new Rectangle(0,0,127,65),IntPtr.Zero,"",false,Path.Combine(directory,"스샷 images"),"PNG",90,444);var data=Pixels(127,65);
            string a=Task.Run(()=>ScreenshotService.Save(request,data)).GetAwaiter().GetResult();string b=Task.Run(()=>ScreenshotService.Save(request,data)).GetAwaiter().GetResult();if(a==b)throw new Exception("Name collision");
            var bytes=File.ReadAllBytes(a);if(bytes[0]!=137||bytes[28]!=0)throw new Exception("PNG signature/interlace");using var image=new Bitmap(a);if(image.Width!=127||image.Height!=65)throw new Exception("Dimensions");
            for(int y=0;y<65;y+=7)for(int x=0;x<127;x+=9){var c=image.GetPixel(x,y);int i=(y*127+x)*4;if(c.A!=255||c.B!=data[i]||c.G!=data[i+1]||c.R!=data[i+2])throw new Exception("PNG pixels/alpha");}
            if(Directory.GetFiles(request.Folder,"*.partial").Length!=0)throw new Exception("Partial files");
        });
        foreach(int sampling in new[]{444,420})foreach(int quality in new[]{1,90,100})Check($"Actual Windows JPG quality {quality} / subsampling {sampling} / decode",()=>
        {
            var request=new ScreenshotRequest(new Rectangle(0,0,127,65),IntPtr.Zero,"",false,Path.Combine(directory,"jpeg"),"JPG",quality,sampling);
            var path=Task.Run(()=>ScreenshotService.Save(request,Pixels(127,65))).GetAwaiter().GetResult();var factors=JpegSampling(path);if(factors.Length!=3||factors[0]!=(sampling==444?0x11:0x22)||factors[1]!=0x11||factors[2]!=0x11)throw new Exception("Sampling "+Convert.ToHexString(factors));
            using var image=new Bitmap(path);if(image.Width!=127||image.Height!=65)throw new Exception("Decoded dimensions");
        });
        Check("Target resolution / window follows position / no even-pixel crop / audio rejection",()=>
        {
            var s=Config("targets");var rect=new Rectangle(Screen.PrimaryScreen!.Bounds.Left+100,Screen.PrimaryScreen.Bounds.Top+100,127,65);var r=ScreenshotService.Prepare(s,rect,s.OutputFolder,false,"DesktopDuplication");if(r.Area!=rect||r.Window!=IntPtr.Zero)throw new Exception("Rectangle");
            s.CaptureTarget="Display";s.CaptureDisplay=Screen.AllScreens[0].DeviceName;if(ScreenshotService.Prepare(s,rect,s.OutputFolder,false,"DesktopDuplication").Area!=Screen.AllScreens[0].Bounds)throw new Exception("Display");
            using var target=new Form{Text="Screenshot target",FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Bounds=rect};target.Show();Application.DoEvents();s.CaptureTarget="Window";s.CaptureWindowHandle=target.Handle.ToInt64();s.CaptureWindowProcessId=Environment.ProcessId;
            WindowCapture.TryBounds(target.Handle,out var actualBounds);r=ScreenshotService.Prepare(s,rect,s.OutputFolder,false,"DesktopDuplication");if(r.Window!=target.Handle||r.Area!=actualBounds||r.CaptureApi!="WindowsGraphicsCapture")throw new Exception("Window target "+r.Area+" expected "+actualBounds);target.Left+=19;Application.DoEvents();if(ScreenshotService.Prepare(s,rect,s.OutputFolder,false,"DesktopDuplication").Area.X!=r.Area.X+19)throw new Exception("Window tracking");target.Close();
            s.CaptureTarget="Audio";try{ScreenshotService.Prepare(s,rect,s.OutputFolder,false,"");throw new Exception("Audio accepted");}catch(InvalidOperationException){}
        });
        Check("Camera click and WM_HOTKEY capture / recording and pause / no video settings read / error cleanup",()=>
        {
            var s=Config("camera");using var form=new MainForm(s,preview:true);form.Show();var inputs=Field<Dictionary<string,Control>>(form,"inputs");var area=Field<AreaForm>(form,"area");area.SetArea(new Rectangle(Screen.PrimaryScreen!.Bounds.Location,new Size(127,65)));
            form.ScreenshotFrameSource=r=>Pixels(r.Area.Width,r.Area.Height);var button=Field<CameraButton>(form,"screenshot");button.PerformClick();Pump(form.ScreenshotTask!);if(Directory.GetFiles(s.OutputFolder,"*.png").Length!=1)throw new Exception("Camera did not save");
            if(Field<Label>(form,"status").Cursor!=Cursors.Default)throw new Exception("Screenshot status has hand cursor");
            SendMessage(form.Handle,0x312,(IntPtr)4,IntPtr.Zero);Pump(form.ScreenshotTask!);if(Directory.GetFiles(s.OutputFolder,"*.png").Length!=2)throw new Exception("Shortcut did not save");
            var session=new RecordingSession(s);typeof(MainForm).GetField("session",Flags)!.SetValue(form,session);typeof(RecordingSession).GetProperty("Active")!.SetValue(session,true);Call(form,"UpdateRecordingVisual");if(!button.Enabled)throw new Exception("Recording screenshot disabled");
            button.PerformClick();Pump(form.ScreenshotTask!);session.TogglePause();button.PerformClick();Pump(form.ScreenshotTask!);if(Directory.GetFiles(s.OutputFolder,"*.png").Length!=4)throw new Exception("Active/paused screenshots");
            typeof(RecordingSession).GetProperty("Active")!.SetValue(session,false);typeof(RecordingSession).GetProperty("Finalizing")!.SetValue(session,true);Call(form,"UpdateRecordingVisual");if(button.Enabled)throw new Exception("Saving screenshot enabled");typeof(RecordingSession).GetProperty("Finalizing")!.SetValue(session,false);Call(form,"UpdateRecordingVisual");
            form.ScreenshotFrameSource=r=>throw new IOException("fixture capture failure");button.PerformClick();Pump(form.ScreenshotTask!);if(!button.Enabled||!Field<Label>(form,"status").Text.Contains("fixture capture failure")||Directory.GetFiles(s.OutputFolder,"*.partial").Length!=0)throw new Exception("Error recovery");
            form.SelectAudioOnly();if(button.Enabled)throw new Exception("Audio camera enabled");form.Close();
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check("Settings JPG controls / save/cancel / top toolbar and short hotkeys / help "+code,()=>
        {
            var s=Config("ui-"+code);s.Language=code;L.Load(code);
            using(var dialog=new EncoderSettingsForm(s))
            {
                dialog.Tabs.SelectedIndex=1;dialog.Show();if(dialog.ScreenshotQuality.Visible||dialog.ScreenshotQualitySlider.Visible||dialog.ScreenshotSubsampling.Visible)throw new Exception("JPG options visible for PNG");dialog.ScreenshotFormat.SelectedItem="JPG";if(!dialog.ScreenshotQuality.Visible||!dialog.ScreenshotSubsampling.Visible||!dialog.ScreenshotQuality.Enabled||!dialog.ScreenshotSubsampling.Enabled)throw new Exception("JPG options unavailable");
                if(!dialog.ScreenshotQuality.Items.Cast<int>().SequenceEqual(new[]{1,10,20,30,40,50,55,60,65,70,75,80,85,90,95,100}))throw new Exception("JPG presets");dialog.ScreenshotQuality.Value=73;if(dialog.ScreenshotQualitySlider.Value!=73)throw new Exception("Input sync");dialog.ScreenshotQualitySlider.Value=44;if(dialog.ScreenshotQuality.Value!=44)throw new Exception("Slider sync");dialog.ScreenshotSubsampling.SelectedItem="4:2:0";
                Snapshot(dialog,code+"-screenshot-settings");
                dialog.ScreenshotSubsampling.Parent!.Controls.OfType<Button>().Single(b=>Equals(b.Tag,"jpeg_subsampling")).PerformClick();
                Application.DoEvents();
                using var help=dialog.OwnedForms.Single(f=>f.Visible&&f.Controls.OfType<RichTextBox>().Any());
                var text=help.Controls.OfType<RichTextBox>().Single().Text;
                if(help.Modal||!text.Contains("4:4:4")||!text.Contains("4:2:0"))throw new Exception("Subsampling help");
                help.Close();dialog.Close();
            }
            if(s.ScreenshotFormat!="PNG"||s.ScreenshotQuality!=90||s.ScreenshotSubsampling!=444)throw new Exception("Cancel changed settings");
            using(var dialog=new EncoderSettingsForm(s)){dialog.ScreenshotFormat.SelectedItem="JPG";dialog.ScreenshotQuality.Value=73;dialog.ScreenshotSubsampling.SelectedItem="4:2:0";dialog.SaveValues();if(dialog.DialogResult!=DialogResult.OK)throw new Exception("Apply options");}s.Save();var saved=new Settings(s.ConfigPath);if(saved.ScreenshotFormat!="JPG"||saved.ScreenshotQuality!=73||saved.ScreenshotSubsampling!=420)throw new Exception("Saved options");
            using var form=new MainForm(s,preview:true);form.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(form,"inputs");var header=Field<FlowLayoutPanel>(form,"bottom");var panel=Field<FlowLayoutPanel>(form,"panel");if(header.Dock!=DockStyle.Top||panel.Top<header.Bottom)throw new Exception("Toolbar not above scrollable settings");
            var pauseButton=Field<PauseButton>(form,"pause");var camera=Field<CameraButton>(form,"screenshot");var record=Field<Button>(form,"record");
            if(pauseButton.PointToScreen(Point.Empty).X<record.PointToScreen(new Point(record.Width,0)).X||camera.PointToScreen(Point.Empty).X<pauseButton.PointToScreen(new Point(pauseButton.Width,0)).X||Field<Button>(form,"compactButton").Left<camera.Right||pauseButton.Text!=""||pauseButton.AccessibleName!=L.T("ui.004"))throw new Exception("Pause icon/order");
            var pauseHint=(ToolTip)typeof(PauseButton).GetField("hint",Flags)!.GetValue(pauseButton)!;var cameraHint=(ToolTip)typeof(CameraButton).GetField("hint",Flags)!.GetValue(camera)!;
            string pauseText=L.T("pause.hint")+"\n"+ShortcutHints.Global(s.PauseKey);
            string cameraText=L.T("screenshot.capture")+"\n"+ShortcutHints.Global(s.ScreenshotKey);
            if(pauseHint.GetToolTip(pauseButton)!=pauseText||pauseHint.GetToolTip(pauseButton.Parent!)!=pauseText||cameraHint.GetToolTip(camera)!=cameraText)throw new Exception("Icon tooltip");
            foreach(var key in new[]{"StartKey","ScreenshotKey","PauseKey","HideKey"})if(inputs[key].Width!=160)throw new Exception("Wide shortcut "+key);
            var start=inputs["StartKey"];var helpButton=start.Parent!.Controls.OfType<Button>().Single(b=>b.Text=="?");if(Math.Abs(helpButton.Top-start.Top)>5)throw new Exception("Shortcut help wrapped");
            void Buttons(){foreach(var name in new[]{"record","screenshot","pause","compactButton"}){var b=Field<Button>(form,name);if(!b.Visible||!form.ClientRectangle.Contains(form.RectangleToClient(b.RectangleToScreen(b.ClientRectangle))))throw new Exception("Toolbar clipped "+name);}}
            var saveButton=Field<Button>(form,"saveButton");
            if(!saveButton.Visible||!panel.Contains(saveButton))throw new Exception("Save settings missing from expanded panel");
            Buttons();Snapshot(form,code+"-top-toolbar");panel.ScrollControlIntoView(inputs["ScreenshotKey"].Parent!);Snapshot(form,code+"-hotkeys");if(header.Top!=0)throw new Exception("Toolbar scrolled");Call(form,"ToggleCompact");Buttons();if(saveButton.Visible)throw new Exception("Settings visible in compact mode");Snapshot(form,code+"-compact");Call(form,"ToggleCompact");
            using var session=new RecordingSession(s);typeof(MainForm).GetField("session",Flags)!.SetValue(form,session);typeof(RecordingSession).GetProperty("Active")!.SetValue(session,true);
            try{Call(form,"UpdateRecordingVisual");if(saveButton.Visible||!Field<Label>(form,"recordingTime").Visible)throw new Exception("Recording clock");Buttons();Snapshot(form,code+"-recording-toolbar");}
            finally{typeof(RecordingSession).GetProperty("Active")!.SetValue(session,false);Call(form,"UpdateRecordingVisual");form.Close();}
        });
        Check("New screenshot shortcut participates in duplicate validation",()=>
        {
            var s=Config("duplicate");s.StartKey="Alt+3";s.ScreenshotKey="Alt+3";using var form=new MainForm(s,preview:true);form.Show();try{Call(form,"ReadSettings");throw new Exception("Duplicate accepted");}catch(TargetInvocationException e) when(e.InnerException?.Message==L.T("ui.095")){}form.Close();
        });
        // This uses only our own temporary fixture window. Keep capture-access diagnostics separate.
        using(var target=new Form{Text="Screenshot capture fixture",FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(Screen.PrimaryScreen!.Bounds.Left+200,Screen.PrimaryScreen.Bounds.Top+200,127,65),BackColor=Color.FromArgb(30,90,180),TopMost=true})
        {
            target.Show();Application.DoEvents();Thread.Sleep(150);var request=new ScreenshotRequest(target.Bounds,IntPtr.Zero,"DesktopDuplication",false,Path.Combine(directory,"actual-screen"),"PNG",90,444);
            try{var task=Task.Run(()=>ScreenshotService.Capture(request));Pump(task);using var image=new Bitmap(task.Result);var pixel=image.GetPixel(63,32);if(Math.Abs(pixel.R-30)>3||Math.Abs(pixel.G-90)>3||Math.Abs(pixel.B-180)>3)throw new Exception("Unexpected fixture pixels "+pixel);File.WriteAllText(Path.Combine(directory,"actual-capture.json"),JsonSerializer.Serialize(new{passed=true,path=task.Result}));}
            catch(Exception e){Environment.ExitCode=1;File.WriteAllText(Path.Combine(directory,"actual-capture.json"),JsonSerializer.Serialize(new{passed=false,error=e.ToString()}));}target.Close();
        }
    }
}
