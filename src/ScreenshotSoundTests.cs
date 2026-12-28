using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class ScreenshotSoundTests
{
    const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int command);
    static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,Flags)!.GetValue(o)!;
    static void Call(object o,string n,params object[] args)=>o.GetType().GetMethod(n,Flags)!.Invoke(o,args);
    static void Pump(Task task){var until=DateTime.UtcNow.AddSeconds(25);while(!task.IsCompleted&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}if(!task.IsCompleted)throw new Exception("Task timeout");task.GetAwaiter().GetResult();}
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{L.Load("ko-KR");action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"screenshot-sound-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string n)=>new(Path.Combine(directory,n+".ini")){Mode="화면만",SystemAudio=false,Microphone=false,Webcam=false,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",OutputFolder=Path.Combine(directory,n),ScreenshotDateFormat="None",Area=new Rectangle(100,100,32,24)};
        Dictionary<string,Control> Inputs(MainForm f)=>Field<Dictionary<string,Control>>(f,"inputs");
        void Shot(MainForm f){Call(f,"RequestScreenshot");Pump(f.ScreenshotTask!);if(f.SoundPlaybackTask is {} sound)Pump(sound);}
        Check("Sound off / default relative WAV / pause unassigned / explicit settings preserved",()=>
        {
            var p=Path.Combine(directory,"defaults.ini");var s=new Settings(p);if(s.ScreenshotSoundEnabled||s.ScreenshotSoundFile!=@".\sound\shutter2.wav"||s.PauseKey!="")throw new Exception("New defaults");File.WriteAllText(p,"[Recorder]\nScreenshotSoundEnabled=True\nScreenshotSoundFile=.\\sound\\shutter4.wav\n[Hotkeys]\nPauseKey=Ctrl+Alt+F10\n");s=new Settings(p);s.Save();var v=new Settings(p);if(v.PauseKey!="Ctrl+Alt+F10"||!v.ScreenshotSoundEnabled||v.ScreenshotSoundFile!=@".\sound\shutter4.wav")throw new Exception("Existing profile changed");
        });
        Check("Portable relative paths / outside and prefix-trap paths absolute / independent of INI or working folder",()=>
        {
            string root=Path.Combine(directory,"program"),inside=Path.Combine(root,"sound","shutter2.wav"),outside=Path.Combine(directory,"program-other","a.wav");if(ScreenshotSoundPaths.Store(inside,root)!=@".\sound\shutter2.wav"||ScreenshotSoundPaths.Store(outside,root)!=Path.GetFullPath(outside)||ScreenshotSoundPaths.Resolve(@".\sound\shutter2.wav",root)!=Path.GetFullPath(inside)||ScreenshotSoundPaths.Store("",root)!="")throw new Exception("Path rule");
        });
        Check("WAV preload / cached playback survives source removal / change and clear / corrupt file handled",()=>
        {
            string file=Path.Combine(directory,"cached.wav");File.Copy(Path.Combine(AppContext.BaseDirectory,"sound","shutter2.wav"),file,true);using var sound=new CaptureSound();int count=0;sound.PlayOverride=_=>count++;sound.Prepare(file);Pump(sound.PlayAsync());File.Delete(file);Pump(sound.PlayAsync());if(count!=2)throw new Exception("Reloaded file during playback");sound.Prepare("");Pump(sound.PlayAsync());if(count!=2)throw new Exception("Clear played");File.WriteAllText(file,"not a WAV");sound.Prepare(file);bool rejected=false;try{Pump(sound.PlayAsync());}catch{rejected=true;}if(!rejected||count!=2)throw new Exception("Invalid WAV accepted");File.Copy(Path.Combine(AppContext.BaseDirectory,"sound","shutter2.wav"),file,true);sound.Prepare(file);Pump(sound.PlayAsync());if(count!=3)throw new Exception("Restored WAV was not reloaded");
        });
        Check("Regular screenshot default silent / enabled once after save / path normalization / clear persists",()=>
        {
            var s=Config("regular");s.Save();using var f=new MainForm(s,preview:true);f.Show();Application.DoEvents();
            f.ScreenshotFrameSource=r=>new byte[r.Area.Width*r.Area.Height*4];int count=0;f.captureSound.PlayOverride=_=>count++;
            Shot(f);if(count!=0||f.SoundPlaybackTask!=null)throw new Exception("Default made sound");
            var ui=Inputs(f);((CheckBox)ui["ScreenshotSoundEnabled"]).Checked=true;Shot(f);
            if(count!=1||!f.HasPendingSettings||new Settings(s.ConfigPath).ScreenshotSoundEnabled)throw new Exception("Enabled/pending");
            Call(f,"SaveSettings");
            if(!new Settings(s.ConfigPath).ScreenshotSoundEnabled)throw new Exception("Enable not saved");
            ui["ScreenshotSoundFile"].Text=Path.Combine(AppContext.BaseDirectory,"sound","shutter1.wav");
            Call(f,"SaveScreenshotSoundOptions");if(s.ScreenshotSoundFile!=@".\sound\shutter1.wav")throw new Exception("Not relative");
            Shot(f);if(count!=2)throw new Exception("Changed clip");
            var row=ui["ScreenshotSoundFile"].Parent!;row.Controls.OfType<Button>().Single(b=>b.Text==L.T("sound.clear")).PerformClick();
            Shot(f);if(count!=2||!f.HasPendingSettings||new Settings(s.ConfigPath).ScreenshotSoundFile=="")throw new Exception("Clear/pending");
            Call(f,"SaveSettings");
            if(new Settings(s.ConfigPath).ScreenshotSoundFile!=""||Directory.GetFiles(s.OutputFolder,"*.png").Length!=4)throw new Exception("Clear/save");
            f.Close();
        });
        Check("Missing WAV never prevents successful image save; no playback; passive error",()=>
        {
            var s=Config("missing");s.ScreenshotSoundEnabled=true;s.ScreenshotSoundFile=Path.Combine(directory,"missing.wav");using var f=new MainForm(s,preview:true);f.Show();Application.DoEvents();f.ScreenshotFrameSource=r=>new byte[r.Area.Width*r.Area.Height*4];int count=0;f.captureSound.PlayOverride=_=>count++;Shot(f);if(count!=0||Directory.GetFiles(s.OutputFolder,"*.png").Length!=1||!Field<string>(f,"statusDetails").Contains("missing.wav"))throw new Exception("Missing sound disrupted save");f.Close();
        });
        Check("Failed explicit save preserves INI and pending change / retry",()=>
        {
            var s=Config("retry");s.Save();using var f=new MainForm(s,preview:true);f.Show();Application.DoEvents();
            var enabled=(CheckBox)Inputs(f)["ScreenshotSoundEnabled"];
            var before=File.ReadAllBytes(s.ConfigPath);
            using(var held=new FileStream(s.ConfigPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            {
                enabled.Checked=true;
                try{Call(f,"SaveSettings");throw new Exception("Locked file was overwritten");}
                catch(TargetInvocationException e) when(e.GetBaseException() is IOException or UnauthorizedAccessException){}
            }
            if(!s.ScreenshotSoundEnabled||!enabled.Checked||!f.HasPendingSettings||!File.ReadAllBytes(s.ConfigPath).SequenceEqual(before))
                throw new Exception("Lost edit or changed original file");
            Call(f,"SaveSettings");
            if(f.HasPendingSettings||!new Settings(s.ConfigPath).ScreenshotSoundEnabled)throw new Exception("Retry not persisted");
            f.Close();
        });
        Check("Region screenshot cancellation is silent; confirmed selection plays once",()=>
        {
            var s=Config("region");s.ScreenshotSoundEnabled=true;
            var shots=new ScreenshotTestFiles(s,directory);
            using var f=new MainForm(s,preview:true);f.Show();Application.DoEvents();
            f.FrozenFrameSource=r=>new byte[r.Width*r.Height*4];int count=0;f.captureSound.PlayOverride=_=>count++;
            bool accept=false,handled=false;
            CaptureSelectionTests.WhenPickerShown(f,p=>{
                handled=true;
                if(!accept){p.HandleKey(Keys.Escape);return;}
                var origin=SystemInformation.VirtualScreen.Location+new Size(30,40);
                p.SetPointer(origin);p.HandleKey(Keys.Enter);
                p.SetPointer(origin+new Size(15,10));p.HandleKey(Keys.Enter);
            });
            foreach(bool confirmed in new[]{false,true})
            {
                accept=confirmed;handled=false;Call(f,"RequestIndependentScreenshot",false);Pump(f.ScreenshotTask!);
                if(f.SoundPlaybackTask is {} audio)Pump(audio);
                if(!handled||count!=(confirmed?1:0))throw new Exception("Selection sound/cancel");
                if(confirmed)shots.RequireNext(s.ScreenshotFormat);else shots.RequireUnchanged();
            }
            f.Close();
        });
        Check("Whole/client active window captures play once per successful save",()=>
        {
            var s=Config("window");s.ScreenshotSoundEnabled=true;using var target=new Form{Text="Sound test window",ClientSize=new Size(180,120),BackColor=Color.CornflowerBlue};target.Show();ShowWindow(target.Handle,5);target.Refresh();Application.DoEvents();using var f=new MainForm(s,preview:true);f.Show();Application.DoEvents();f.ForegroundWindowSource=()=>target.Handle;int count=0;f.captureSound.PlayOverride=_=>count++;foreach(int id in new[]{7,6}){SendMessage(f.Handle,0x312,(IntPtr)id,IntPtr.Zero);Pump(f.ScreenshotTask!);Pump(f.SoundPlaybackTask!);}if(count!=2||Directory.GetFiles(s.OutputFolder,"*.png").Length!=2)throw new Exception("Window sound count");f.Close();target.Close();
        });
        Check("Startup failure red and no dialogs; unchanged startup failure suppressed; edited failure distinct; success and clear reset",()=>
        {
            var s=Config("registration");HotkeyPickerTests.UseExclusiveHotkeys(s);s.StartKey="Ctrl+Alt+Shift+F22";using var f=new MainForm(s);bool allow=false;int notices=0;string last="";f.RegisterHotkey=(h,id,mod,key)=>id!=1||allow;f.HotkeyFailureNotice=text=>{notices++;last=text;};f.Show();ShowWindow(f.Handle,5);Application.DoEvents();var box=(HotkeyBox)Inputs(f)["StartKey"];if(!box.HasRegistrationFailure||notices!=1)throw new Exception("Startup behavior");Call(f,"RegisterKeys");if(notices!=1)throw new Exception("Startup failure repeated");f.CommitShortcut("PauseKey","Ctrl+Alt+Shift+F21");Call(f,"RegisterKeys");if(notices!=1)throw new Exception("Other key repeated startup failure");f.CommitShortcut("StartKey","Ctrl+Alt+Shift+F23");Call(f,"RegisterKeys");if(notices!=2||!last.Contains("F23"))throw new Exception("New registration error missing");allow=true;Call(f,"RegisterKeys");if(box.HasRegistrationFailure)throw new Exception("Success still red");allow=false;f.CommitShortcut("StartKey","");Call(f,"RegisterKeys");if(box.HasRegistrationFailure)throw new Exception("Cleared still red");f.Close();
        });
        Check("Real OS shortcut conflict at startup is red; released reservation recovers without notice",()=>
        {
            using var owner=new Form();_=owner.Handle;if(!Native.RegisterHotKey(owner.Handle,500,0x4007,135))throw new Exception("Could not reserve F24 fixture");try{var s=Config("native-conflict");HotkeyPickerTests.UseExclusiveHotkeys(s);s.StartKey="Ctrl+Alt+Shift+F24";using var f=new MainForm(s);int notices=0;f.HotkeyFailureNotice=_=>notices++;f.Show();ShowWindow(f.Handle,5);Application.DoEvents();var box=(HotkeyBox)Inputs(f)["StartKey"];if(!box.HasRegistrationFailure||notices!=1)throw new Exception("OS failure not marked");Native.UnregisterHotKey(owner.Handle,500);Call(f,"RegisterKeys");if(box.HasRegistrationFailure||notices!=1||!Field<List<int>>(f,"hotkeys").Contains(1))throw new Exception("OS recovery");f.Close();}finally{Native.UnregisterHotKey(owner.Handle,500);}
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check("Sound rows and shortcut order / file controls fit / help / localization "+code,()=>
        {
            var s=Config("layout-"+code);s.Language=code;L.Load(code);using var f=new MainForm(s,preview:true);f.Show();Application.DoEvents();var ui=Inputs(f);var panel=Field<MainSettingsPanel>(f,"panel");int Index(string key)=>panel.Controls.GetChildIndex(ui[key].Parent!);if(!(Index("HideKey")<Index("ScreenshotSoundEnabled")&&Index("ScreenshotSoundEnabled")<Index("ScreenshotSoundFile")&&Index("ScreenshotSoundFile")<Index("ScreenshotKey")))throw new Exception("Order");var row=ui["ScreenshotSoundFile"].Parent!;if(row.Controls.OfType<Button>().Count()!=3||!row.Controls.OfType<Button>().Any(b=>b.Text==L.T("sound.change"))||!row.Controls.OfType<Button>().Any(b=>b.Text==L.T("sound.clear")))throw new Exception("File buttons");foreach(Control c in row.Controls)if(c.Right>row.ClientSize.Width)throw new Exception("Clipped sound file control");if(((CheckBox)ui["ScreenshotSoundEnabled"]).Checked)throw new Exception("Default checked");panel.ScrollControlIntoView(row);using var bmp=new Bitmap(f.Width,f.Height);f.DrawToBitmap(bmp,new Rectangle(Point.Empty,f.Size));bmp.Save(Path.Combine(directory,code+"-sound-settings.png"));using var help=new HelpService();if(help.Read("screenshot_sound","").Length<300)throw new Exception("Sound help missing");f.Close();
        });
    }
}
