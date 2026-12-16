using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class HotkeyPickerTests
{
    const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int command);
    static T Field<T>(object obj,string key)=>(T)obj.GetType().GetField(key,Flags)!.GetValue(obj)!;
    static void Raise(object obj,string method,object e)=>obj.GetType().GetMethod(method,Flags)!.Invoke(obj,new[]{e});
    static void Begin(HotkeyBox box)
    {
        Raise(box,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,5,4,0));
        if(!box.IsCapturing)throw new Exception("Click did not start capture");
    }
    internal static void Enter(HotkeyBox box,Keys keys){Begin(box);box.AcceptKey(keys);}
    internal static void Save(MainForm main)=>typeof(MainForm).GetMethod("SaveSettings",Flags)!.Invoke(main,null);
    internal static bool ExpectsShortcutHelp(string key)=>key is "RegionScreenshotKey" or "RegionCropScreenshotKey" or "DirectXScreenshotKey" or "FullScreenScreenshotKey";
    internal static void UseExclusiveHotkeys(Settings s)
    {
        s.AllowOverlappingHotkeys=false;s.PassGlobalHotkeys=false;
        foreach(var key in Settings.GlobalHotkeyFields)typeof(Settings).GetField(key)!.SetValue(s,"");
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{L.Load("ko-KR");action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"hotkey-picker-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){Mode="화면만",SystemAudio=false,Microphone=false,Webcam=false,StartKey="",ScreenshotKey="",PauseKey="",HideKey="",RegionScreenshotKey="",ClientScreenshotKey="",OutputFolder=Path.Combine(directory,name)};
        Check("Pending shortcut / explicit INI save / stops capture and caret / Escape / clear",()=>
        {
            var s=Config("immediate");s.StartKey="Alt+2";s.Save();using var main=new MainForm(s,preview:true);main.Show();Application.DoEvents();var boxes=Field<Dictionary<string,Control>>(main,"inputs");var box=(HotkeyBox)boxes["StartKey"];
            box.Focus();if(box.IsCapturing)throw new Exception("Focus started key capture");
            Enter(box,Keys.Control|Keys.Shift|Keys.F9);
            if(s.StartKey!="Ctrl+Shift+F9"||new Settings(s.ConfigPath).StartKey!="Alt+2"||!main.HasPendingSettings||
                box.Focused||box.IsCapturing||Field<bool>(main,"capturingKey"))throw new Exception("Pending update/focus");
            Save(main);
            if(main.HasPendingSettings||new Settings(s.ConfigPath).StartKey!=s.StartKey)throw new Exception("Save not persisted");
            Enter(box,Keys.Escape);if(s.StartKey!="Ctrl+Shift+F9")throw new Exception("Escape changed value");
            box.ClearShortcut();
            if(s.StartKey!=""||!main.HasPendingSettings||new Settings(s.ConfigPath).StartKey!="Ctrl+Shift+F9")throw new Exception("Clear not pending");
            Save(main);if(main.HasPendingSettings||new Settings(s.ConfigPath).StartKey!="")throw new Exception("Clear not persisted");
            main.Close();
        });
        Check("Duplicate rejected / UI and INI preserved / notification / local conflict",()=>
        {
            var s=Config("duplicates");s.StartKey="Alt+2";s.Save();using var main=new MainForm(s,preview:true);main.Show();Application.DoEvents();var boxes=Field<Dictionary<string,Control>>(main,"inputs");string? notice=null;main.ShortcutNotice=text=>notice=text;
            Enter((HotkeyBox)boxes["RegionScreenshotKey"],Keys.Alt|Keys.D2);
            var loaded=new Settings(s.ConfigPath);
            if(s.StartKey!="Alt+2"||loaded.StartKey!="Alt+2"||loaded.RegionScreenshotKey!=""||s.RegionScreenshotKey!=""||
                ((HotkeyBox)boxes["StartKey"]).Value!="Alt+2"||((HotkeyBox)boxes["RegionScreenshotKey"]).Value!=""||
                notice==null||!notice.Contains(L.T("ui.055")))throw new Exception("Duplicate changed assignment or missing notice");
            notice=null;Enter((HotkeyBox)boxes["CaptureLockYKey"],Keys.X);
            if(s.CaptureLockXKey!="X"||s.CaptureLockYKey!="Y"||notice==null||!notice.Contains(L.T("picker.lockXKey")))throw new Exception("Local duplicate");
            main.Close();
        });
        Check("PrintScreen release-only input / modifier combination / alias code",()=>
        {
            var s=Config("printscreen");using var main=new MainForm(s,preview:true);main.Show();var box=(HotkeyBox)Field<Dictionary<string,Control>>(main,"inputs")["ScreenshotKey"];
            Begin(box);Raise(box,"OnKeyUp",new KeyEventArgs(Keys.PrintScreen));if(s.ScreenshotKey!="PrintScreen"||Native.ParseKey(s.ScreenshotKey).Key!=44)throw new Exception("Release-only PrintScreen");
            Begin(box);Raise(box,"OnKeyUp",new KeyEventArgs(Keys.Control|Keys.PrintScreen));if(s.ScreenshotKey!="Ctrl+PrintScreen"||Native.ParseKey(s.ScreenshotKey)!=(0x4002u,44u))throw new Exception("PrintScreen modifiers");main.Close();
            s.CaptureLockXKey="PrintScreen";using var frozen=new FrozenDesktop(new Rectangle(0,0,100,100),new byte[100*100*4]);using var picker=new FrozenSelectionForm(frozen,s,false);Raise(picker,"OnKeyUp",new KeyEventArgs(Keys.PrintScreen));if(!Field<bool>(picker,"lockX"))throw new Exception("Selection PrintScreen on release");
        });
        Check("Region PrintScreen keeps the original chord across repeats and release",()=>
        {
            var s=Config("chords");s.CaptureLockXKey="PrintScreen";s.CaptureLockYKey="Ctrl+PrintScreen";s.CaptureCopyKey="";
            for(uint mods=0;mods<16;mods++)
            {
                var packets=new List<RegionInputPacket>();
                var router=new RegionInputRouter(s,packet=>{packets.Add(packet);return true;});
                bool drained=false;router.Drained=()=>drained=true;
                const uint key=(uint)Keys.PrintScreen;
                if(!router.Key(key,true,mods,1)||!router.Key(key,true,0,2)||!router.Key(key,false,0,3))
                    throw new Exception($"Leaked PrintScreen {mods}");
                router.End();
                if(!drained)throw new Exception($"Stuck PrintScreen {mods}");
                if(mods is 0 or 2)
                {
                    var expected=mods==0?Keys.PrintScreen:Keys.Control|Keys.PrintScreen;
                    if(packets.Count!=2||!packets[0].Down||packets[1].Down||packets.Any(p=>p.Key!=expected))
                        throw new Exception($"Lost original chord {mods}");
                }
                else if(packets.Count!=0)throw new Exception($"Unassigned chord forwarded {mods}");
            }
        });
        Check("Actual global registration: previous key freed and new key owned immediately",()=>
        {
            var s=Config("native");UseExclusiveHotkeys(s);s.StartKey="Ctrl+Alt+Shift+F20";using var main=new MainForm(s);main.HotkeyFailureNotice=m=>throw new Exception(m);main.Show();ShowWindow(main.Handle,5);Application.DoEvents();
            using var probe=new Form();_ = probe.Handle;
            if(Native.RegisterHotKey(probe.Handle,100,0x4007,131)){Native.UnregisterHotKey(probe.Handle,100);throw new Exception("Original F20 not registered");}
            var box=(HotkeyBox)Field<Dictionary<string,Control>>(main,"inputs")["StartKey"];Enter(box,Keys.Control|Keys.Alt|Keys.Shift|Keys.F21);
            bool oldFree=Native.RegisterHotKey(probe.Handle,100,0x4007,131),newFree=Native.RegisterHotKey(probe.Handle,101,0x4007,132);if(oldFree)Native.UnregisterHotKey(probe.Handle,100);if(newFree)Native.UnregisterHotKey(probe.Handle,101);
            if(!oldFree||newFree||Field<bool>(main,"capturingKey"))throw new Exception("Old/new global registration");main.Close();
        });
        foreach(var code in new[]{"ko-KR","en-US"})Check("Main shortcuts / moved fields and help / scroll end / labels "+code,()=>
        {
            var s=Config("ui-"+code);s.Language=code;using var main=new MainForm(s,preview:true);main.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(main,"inputs");var panel=Field<FlowLayoutPanel>(main,"panel");
            foreach(var key in MainForm.ExtraShortcutKeys)
            {
                var box=inputs[key];
                if(!panel.Contains(box)||box.Parent!.Controls.OfType<Button>().Any(b=>b.Text=="?")!=ExpectsShortcutHelp(key))
                    throw new Exception("Missing moved key/help "+key);
            }
            if(code=="ko-KR"&&new[]{"picker.lockXKey","picker.lockYKey","picker.copyKey"}.Any(id=>!L.T(id).StartsWith("(영역 지정 중)")))
                throw new Exception("Korean labels");
            var last=inputs["CaptureCopyKey"];panel.ScrollControlIntoView(last);Application.DoEvents();if(!panel.ClientRectangle.Contains(panel.RectangleToClient(last.RectangleToScreen(last.ClientRectangle))))throw new Exception("Last row clipped");
            using(var image=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(image,new Rectangle(Point.Empty,main.Size));image.Save(Path.Combine(directory,code+"-shortcuts.png"));}main.Close();
            using var dialog=new EncoderSettingsForm(s);dialog.Tabs.SelectedIndex=1;dialog.Show();Application.DoEvents();if(dialog.Pages[1].Controls.OfType<FlowLayoutPanel>().SelectMany(row=>row.Controls.OfType<HotkeyBox>()).Any())throw new Exception("Old settings controls remain");using var screenshot=new Bitmap(dialog.Width,dialog.Height);dialog.DrawToBitmap(screenshot,new Rectangle(Point.Empty,dialog.Size));screenshot.Save(Path.Combine(directory,code+"-screenshot-settings.png"));dialog.Close();
        });
        Check("Two clicks with arrow adjustment use actual pointer / no finish on first release / exact bounds",()=>
        {
            var oldCursor=Cursor.Position;try
            {
                var bounds=Screen.PrimaryScreen!.Bounds;var pixels=new byte[bounds.Width*bounds.Height*4];using var frozen=new FrozenDesktop(bounds,pixels);using var picker=new FrozenSelectionForm(frozen,Config("mouse"),false);picker.Show();ShowWindow(picker.Handle,5);picker.Activate();Application.DoEvents();
                var start=new Point(bounds.Left+100,bounds.Top+100);Cursor.Position=start;
                void Mouse(string method,MouseButtons button,Point p)=>Raise(picker,method,new MouseEventArgs(button,1,picker.PointToClient(p).X,picker.PointToClient(p).Y,0));
                Mouse("OnMouseMove",MouseButtons.None,start);
                picker.HandleKey(Keys.Right);Raise(picker,"OnKeyUp",new KeyEventArgs(Keys.Right));start.X++;bool warped=Cursor.Position==start;File.WriteAllText(Path.Combine(directory,"cursor-warp-access.json"),JsonSerializer.Serialize(new{passed=warped,actual=Cursor.Position.ToString(),expected=start.ToString()}));
                var physical=warped?Cursor.Position:start-new Size(1,0);
                Mouse("OnMouseDown",MouseButtons.Left,physical);Mouse("OnMouseUp",MouseButtons.Left,physical);if(picker.IsDisposed||picker.DialogResult==DialogResult.OK)throw new Exception("First release finished");
                for(int i=0;i<3;i++){picker.HandleKey(Keys.Right);Raise(picker,"OnKeyUp",new KeyEventArgs(Keys.Right));}picker.HandleKey(Keys.Down);Raise(picker,"OnKeyUp",new KeyEventArgs(Keys.Down));
                Mouse("OnMouseDown",MouseButtons.Left,warped?Cursor.Position:physical);if(picker.SelectedArea!=new Rectangle(start,new Size(4,2)))throw new Exception("Arrow/click bounds "+picker.SelectedArea);
            }
            finally{Cursor.Position=oldCursor;}
        });
        Check("Independent region does not flash recording rectangle; regular screenshots still do",()=>
        {
            var s=Config("flash");var shots=new ScreenshotTestFiles(s,directory);s.ScreenshotDateFormat="None";using var main=new MainForm(s,preview:true);main.Show();Application.DoEvents();var area=Field<AreaForm>(main,"area");area.Show();var color=area.BorderColor;bool flashed=false;
            main.FrozenFrameSource=r=>new byte[r.Width*r.Height*4];
            bool selected=false;
            int flashColor=area.BorderColors.Screenshot.ToArgb();
            CaptureSelectionTests.WhenPickerShown(main,picker=>{
                selected=true;
                var origin=SystemInformation.VirtualScreen.Location+new Size(30,40);
                picker.SetPointer(origin);picker.HandleKey(Keys.Enter);
                picker.SetPointer(origin+new Size(15,10));picker.HandleKey(Keys.Enter);
            });
            typeof(MainForm).GetMethod("RequestIndependentScreenshot",Flags)!.Invoke(main,new object[]{false});
            var until=DateTime.UtcNow.AddSeconds(15);
            while(main.ScreenshotTask?.IsCompleted!=true&&DateTime.UtcNow<until)
            {
                Application.DoEvents();flashed|=area.BorderColor.ToArgb()==flashColor;Thread.Sleep(5);
            }
            if(main.ScreenshotTask?.IsCompleted!=true||!selected||flashed||area.BorderColor!=color)throw new Exception("Region flash/state");
            main.ScreenshotTask.GetAwaiter().GetResult();
            shots.RequireNext(s.ScreenshotFormat);
            area.FlashScreenshot();if(area.BorderColor.ToArgb()!=flashColor)throw new Exception("Regular screenshot flash removed");area.EndScreenshotFlash();main.Close();
        });
        L.Load("ko-KR");
    }
}
