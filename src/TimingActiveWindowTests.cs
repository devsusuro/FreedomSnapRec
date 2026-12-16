using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class TimingActiveWindowTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int command);
    static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,Flags)!.GetValue(o)!;
    static void Raise(object o,string n,object arg)=>o.GetType().GetMethod(n,Flags)!.Invoke(o,new[]{arg});
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string n,Action action){try{L.Load("ko-KR");action();results.Add(new{name=n,passed=true});}catch(Exception e){results.Add(new{name=n,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"timing-active-window-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string n)=>new(Path.Combine(directory,n+".ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",OutputFolder=Path.Combine(directory,n),ScreenshotDateFormat="None"};
        Check("Hotkeys section / timing defaults / disabled new shortcut / roundtrip / invalid INI clamped",()=>
        {
            var f=Path.Combine(directory,"legacy.ini");File.WriteAllText(f,"[Hotkeys]\nStartKey=Alt+7\n");var s=new Settings(f);if(s.ActiveWindowScreenshotKey!=""||s.AreaArrowInitialDelayMs!=200||s.AreaArrowRepeatDelayMs!=10||s.RegionArrowInitialDelayMs!=200||s.RegionArrowRepeatDelayMs!=10||s.StartKey!="Alt+7")throw new Exception("Defaults");
            s.AreaArrowInitialDelayMs=650;s.AreaArrowRepeatDelayMs=47;s.RegionArrowInitialDelayMs=330;s.RegionArrowRepeatDelayMs=17;s.ActiveWindowScreenshotKey="Ctrl+F11";s.Save();var v=new Settings(f);if(v.AreaArrowInitialDelayMs!=650||v.AreaArrowRepeatDelayMs!=47||v.RegionArrowInitialDelayMs!=330||v.RegionArrowRepeatDelayMs!=17||v.ActiveWindowScreenshotKey!="Ctrl+F11")throw new Exception("Roundtrip");
            File.WriteAllText(f,"[Recorder]\nAreaArrowInitialDelayMs=0\nAreaArrowRepeatDelayMs=10000\nRegionArrowInitialDelayMs=invalid\nRegionArrowRepeatDelayMs=-1\n");v=new Settings(f);if(v.AreaArrowInitialDelayMs!=1||v.AreaArrowRepeatDelayMs!=1000||v.RegionArrowInitialDelayMs!=200||v.RegionArrowRepeatDelayMs!=1)throw new Exception("Clamp/fallback");
        });
        Check("Advanced timing changes pending until saved / cancel and invalid input preserve all values",()=>
        {
            var s=Config("save");s.Save();
            using(var f=new EncoderSettingsForm(s))
            {
                f.AreaArrowInitialDelay.Value=640;f.AreaArrowRepeatDelay.Value=49;f.RegionArrowInitialDelay.Value=350;f.RegionArrowRepeatDelay.Value=18;
                f.SaveValues();
                if(f.DialogResult!=DialogResult.OK||s.AreaArrowInitialDelayMs!=640||s.AreaArrowRepeatDelayMs!=49||
                   s.RegionArrowInitialDelayMs!=350||s.RegionArrowRepeatDelayMs!=18||new Settings(s.ConfigPath).AreaArrowInitialDelayMs!=200)
                    throw new Exception("Pending timing");
            }
            s.Save();var v=new Settings(s.ConfigPath);
            if(v.AreaArrowInitialDelayMs!=640||v.AreaArrowRepeatDelayMs!=49||v.RegionArrowInitialDelayMs!=350||v.RegionArrowRepeatDelayMs!=18)
                throw new Exception("UI persistence");
            using(var f=new EncoderSettingsForm(s)){f.AreaArrowInitialDelay.Value=700;f.RegionArrowRepeatDelay.Value=99;}if(s.AreaArrowInitialDelayMs!=640||s.RegionArrowRepeatDelayMs!=18)throw new Exception("Cancel changed values");
            // An invalid output prefix aborts before writing and rolls back timing fields.
            using(var f=new EncoderSettingsForm(s)){f.AreaArrowInitialDelay.Value=701;f.RecordingPrefix.Text="invalid/";f.SaveValues();if(f.Save.Enabled||f.DialogResult==DialogResult.OK)throw new Exception("Invalid prefix accepted");}if(s.AreaArrowInitialDelayMs!=640||new Settings(s.ConfigPath).AreaArrowInitialDelayMs!=640)throw new Exception("Invalid save changed timing");
        });
        Check("Custom recording rectangle timing applies on startup and refresh; acceleration retained",()=>
        {
            var s=Config("area");s.AreaArrowInitialDelayMs=430;s.AreaArrowRepeatDelayMs=37;using var main=new MainForm(s,preview:true);var a=Field<AreaForm>(main,"area");Raise(a,"OnKeyDown",new KeyEventArgs(Keys.Right));var t=Field<System.Windows.Forms.Timer>(a,"moveTimer");if(t.Interval!=430)throw new Exception("Startup initial timing");Raise(t,"OnTick",EventArgs.Empty);if(t.Interval!=37)throw new Exception("Repeat setting");Raise(a,"OnKeyUp",new KeyEventArgs(Keys.Right));if(AreaForm.ArrowStep(829,430)!=1||AreaForm.ArrowStep(830,430)!=2)throw new Exception("Acceleration offset");s.AreaArrowInitialDelayMs=540;s.AreaArrowRepeatDelayMs=19;typeof(MainForm).GetMethod("ApplyArrowTiming",Flags)!.Invoke(main,null);Raise(a,"OnKeyDown",new KeyEventArgs(Keys.Right));if(t.Interval!=540)throw new Exception("Refresh initial timing");Raise(t,"OnTick",EventArgs.Empty);if(t.Interval!=19)throw new Exception("Refresh repeat timing");Raise(a,"OnKeyUp",new KeyEventArgs(Keys.Right));
        });
        Check("Custom region timing exact boundaries and key release",()=>
        {
            var s=Config("region");s.RegionArrowInitialDelayMs=360;s.RegionArrowRepeatDelayMs=17;using var d=new FrozenDesktop(new Rectangle(0,0,640,480),new byte[640*480*4]);using var p=new FrozenSelectionForm(d,s,false);long now=0;p.MotionClock=()=>now;p.SetPointer(new Point(30,40));p.HandleKey(Keys.Enter);p.HandleKey(Keys.Right);if(Field<System.Windows.Forms.Timer>(p,"repeat").Interval!=360)throw new Exception("Custom initial timer");foreach(var sample in new[]{(359L,2),(360L,3),(376L,3),(377L,4),(394L,5)}){now=sample.Item1;p.SynchronizeMotion(now);if(p.Selection.Width!=sample.Item2)throw new Exception("Boundary "+now);}Raise(p,"OnKeyUp",new KeyEventArgs(Keys.Right));now=1000;p.RefreshPreview();if(p.Selection.Width!=5)throw new Exception("Release");
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check("Tabs / shortcut order / no overlap / help and layout "+code,()=>
        {
            L.Load(code);var s=Config("layout-"+code);s.Language=code;using var main=new MainForm(s,preview:true);main.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(main,"inputs");var panel=Field<MainSettingsPanel>(main,"panel");var whole=inputs["ActiveWindowScreenshotKey"];var client=inputs["ClientScreenshotKey"];if(panel.Controls.GetChildIndex(whole.Parent!)>=panel.Controls.GetChildIndex(client.Parent!))throw new Exception("Shortcut order");
            foreach(var key in MainForm.ExtraShortcutKeys){var box=inputs[key];var row=box.Parent!;var label=row.Controls.OfType<Label>().First();if(label.Right>box.Left||row.Controls.OfType<Button>().Any(b=>b.Text=="?")!=HotkeyPickerTests.ExpectsShortcutHelp(key))throw new Exception("Overlap/help "+key);foreach(Control c in row.Controls)if(c.Right>row.ClientSize.Width)throw new Exception("Clipped control "+key+" "+c.Text);if(label.Height<TextRenderer.MeasureText(label.Text,label.Font,new Size(label.Width,0),TextFormatFlags.WordBreak).Height)throw new Exception("Clipped label "+key);}
            panel.AutoScrollPosition=new Point(0,int.MaxValue);Application.DoEvents();using(var bmp=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(bmp,new Rectangle(Point.Empty,main.Size));bmp.Save(Path.Combine(directory,code+"-shortcuts.png"));}main.Close();
            using var f=new EncoderSettingsForm(s);f.Show();Application.DoEvents();if(f.AreaArrowInitialDelay.Parent!.Parent!=f.Pages[0]||f.RegionArrowRepeatDelay.Parent!.Parent!=f.Pages[1])throw new Exception("Wrong tab");for(int i=0;i<2;i++){f.Tabs.SelectedIndex=i;f.Pages[i].AutoScrollPosition=new Point(0,int.MaxValue);Application.DoEvents();using var bmp=new Bitmap(f.Width,f.Height);f.DrawToBitmap(bmp,new Rectangle(Point.Empty,f.Size));bmp.Save(Path.Combine(directory,code+"-tab"+i+".png"));}using var help=new HelpService();foreach(string topic in new[]{"arrow_timing"})if(help.Read(topic,"").Length<100)throw new Exception("Missing help");f.Close();
        });
        Check("Duplicate rejected / exclusive global registration / explicit save and clear",()=>
        {
            var s=Config("shortcut");HotkeyPickerTests.UseExclusiveHotkeys(s);s.StartKey="Ctrl+Alt+Shift+F22";s.Save();
            using var main=new MainForm(s);main.HotkeyFailureNotice=text=>throw new Exception(text);
            main.Show();ShowWindow(main.Handle,5);Application.DoEvents();
            string? notice=null;main.ShortcutNotice=text=>notice=text;
            var box=(HotkeyBox)Field<Dictionary<string,Control>>(main,"inputs")["ActiveWindowScreenshotKey"];
            var ids=Field<List<int>>(main,"hotkeys");
            HotkeyPickerTests.Enter(box,Keys.Control|Keys.Alt|Keys.Shift|Keys.F22);
            if(s.StartKey!="Ctrl+Alt+Shift+F22"||s.ActiveWindowScreenshotKey!=""||box.Value!=""||notice==null||!ids.Contains(1)||ids.Contains(7))
                throw new Exception("Duplicate changed registration");
            HotkeyPickerTests.Enter(box,Keys.Control|Keys.Alt|Keys.Shift|Keys.F23);
            if(s.ActiveWindowScreenshotKey!="Ctrl+Alt+Shift+F23"||new Settings(s.ConfigPath).ActiveWindowScreenshotKey!=""||box.Focused||!ids.Contains(7))
                throw new Exception("Pending registration");
            HotkeyPickerTests.Save(main);
            if(new Settings(s.ConfigPath).ActiveWindowScreenshotKey!=s.ActiveWindowScreenshotKey)throw new Exception("Not persisted");
            box.ClearShortcut();
            if(ids.Contains(7)||!main.HasPendingSettings)throw new Exception("Registration not cleared");
            HotkeyPickerTests.Save(main);
            if(new Settings(s.ConfigPath).ActiveWindowScreenshotKey!="")throw new Exception("Clear not persisted");
            main.Close();
        });
        Check("Whole active HWND route keeps title/borders; client route removes them; target read once",()=>
        {
            using var target=new Form{Text="Whole window capture fixture",ClientSize=new Size(220,140),BackColor=Color.FromArgb(32,91,181),StartPosition=FormStartPosition.Manual,Location=Screen.PrimaryScreen!.WorkingArea.Location+new Size(100,100)};target.Show();ShowWindow(target.Handle,5);target.Refresh();Application.DoEvents();if(!WindowCapture.TryBounds(target.Handle,out var whole)||!WindowCapture.TryClientBounds(target.Handle,out var client))throw new Exception("Fixture bounds");var s=Config("whole");var original=s.Area;using var main=new MainForm(s,preview:true);main.Show();Application.DoEvents();main.FrozenFrameSource=_=>throw new Exception("Must not freeze desktop");CaptureSelectionTests.IsolateForegroundReads(main);int reads=0;main.ForegroundWindowSource=()=>{reads++;return target.Handle;};
            var files=new List<string>();
            foreach(int id in new[]{7,6})
            {
                SendMessage(main.Handle,0x312,(IntPtr)id,IntPtr.Zero);
                var until=DateTime.UtcNow.AddSeconds(20);
                while(main.ScreenshotTask?.IsCompleted!=true&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}
                if(main.ScreenshotTask?.IsCompleted!=true)throw new Exception("Capture timeout");
                main.ScreenshotTask.GetAwaiter().GetResult();
                if(Application.OpenForms.OfType<FrozenSelectionForm>().Any())throw new Exception("Picker shown");
                // Filename sort order depends on culture. Bind each file to the command that produced it.
                files.Add(Directory.GetFiles(s.OutputFolder,"*.png").Except(files).Single());
                if(reads!=files.Count)throw new Exception($"Unexpected foreground read count {reads} for command {id}");
            }
            if(s.Area!=original||s.CaptureTarget!="Rectangle")throw new Exception("Target/state");
            using var all=new Bitmap(files[0]);using var contents=new Bitmap(files[1]);
            if(all.Size!=whole.Size||contents.Size!=client.Size||all.Size==contents.Size||
               all.GetPixel(client.X-whole.X+10,client.Y-whole.Y+10).ToArgb()!=target.BackColor.ToArgb()||
               contents.GetPixel(10,10).ToArgb()!=target.BackColor.ToArgb())throw new Exception("Whole/client pixels");
            main.Close();target.Close();
        });
    }
}
