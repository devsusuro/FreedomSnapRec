using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class M4aShortcutTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,Flags)!.GetValue(o)!;
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"m4a-shortcut-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        var path=Path.Combine(directory,"profile.ini");var settings=new Settings(path){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",ActiveWindowScreenshotKey=""};
        Check("M4A local F6 and empty global / game F5 / INI roundtrip",()=>
        {
            if(settings.AudioM4aKey!=""||settings.LocalAudioM4aKey!="F6"||settings.LocalGameWindowMenuKey!="F5"||settings.LocalAudioMp3Key!="")throw new Exception("Default");
            settings.AllowOverlappingHotkeys=false;
            foreach(var field in Settings.GlobalHotkeyFields)typeof(Settings).GetField(field)!.SetValue(settings,"");
            settings.AudioM4aKey="Ctrl+Alt+F12";settings.LocalAudioM4aKey="Ctrl+F12";settings.Save();var loaded=new Settings(path);if(loaded.AudioM4aKey!=settings.AudioM4aKey||loaded.LocalAudioM4aKey!=settings.LocalAudioM4aKey)throw new Exception("Roundtrip");
        });
        using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();main.ShortcutNotice=_=>{};
        var inputs=Field<Dictionary<string,Control>>(main,"inputs");
        Check("MP3 directly above M4A; borrowed fields survive closing",()=>
        {
            using(var dialog=main.CreateTargetShortcutDialog())
            {
                dialog.Show();Application.DoEvents();
                foreach(var pair in new[]{("LocalAudioM4aKey","LocalAudioMp3Key"),("AudioM4aKey","AudioMp3Key")})
                {
                    var a=inputs[pair.Item1];var b=inputs[pair.Item2];if(a.FindForm()!=dialog||b.Parent!.Parent!.Controls.GetChildIndex(b.Parent)!=a.Parent!.Parent!.Controls.GetChildIndex(a.Parent)-1)throw new Exception("Row order");
                }
                using var image=new Bitmap(dialog.Width,dialog.Height);dialog.DrawToBitmap(image,new Rectangle(Point.Empty,dialog.Size));image.Save(Path.Combine(directory,"shortcuts.png"));dialog.Close();
            }
            if(inputs["AudioM4aKey"].IsDisposed||inputs["LocalAudioM4aKey"].Parent!=null)throw new Exception("Borrowed field lifetime");
        });
        Check("Local selects AAC/M4A; explicit MP3; global id17 dispatches M4A",()=>
        {
            if(!main.HandleFunctionKey(Keys.Control|Keys.F12)||settings.CaptureTarget!="Audio"||settings.AudioCodec!="AAC")throw new Exception("Local M4A");
            main.CommitShortcut("LocalAudioMp3Key","Ctrl+F18");if(!main.HandleFunctionKey(Keys.Control|Keys.F18)||settings.AudioCodec!="MP3")throw new Exception("Local MP3");
            var message=Message.Create(main.Handle,0x312,(IntPtr)17,IntPtr.Zero);typeof(MainForm).GetMethod("WndProc",Flags)!.Invoke(main,new object[]{message});if(settings.AudioCodec!="AAC")throw new Exception("Global M4A");
            main.BuildTargetMenu();if(!Field<ContextMenuStrip>(main,"targetMenu").Items.OfType<ToolStripMenuItem>().Single(i=>i.Tag is "Audio").DropDownItems.OfType<ToolStripMenuItem>().Single(i=>i.Tag is "AudioAAC").Text!.Contains("Ctrl+F12"))throw new Exception("Menu hint");
        });
        Check("M4A participates in duplicate rejection and registration; key clear saved",()=>
        {
            main.CommitShortcut("LocalAudioM4aKey","F5");if(settings.LocalGameWindowMenuKey!="F5"||settings.LocalAudioM4aKey!="Ctrl+F12")throw new Exception("Duplicate");
            main.CommitShortcut("AudioM4aKey","Ctrl+F12");if(settings.LocalAudioM4aKey!="Ctrl+F12"||settings.AudioM4aKey!="Ctrl+Alt+F12")throw new Exception("Cross scope duplicate");
            var ids=new List<int>();main.RegisterHotkey=(h,id,m,k)=>{ids.Add(id);return true;};main.HotkeyFailureNotice=_=>{};
            typeof(MainForm).GetField("preview",Flags)!.SetValue(main,false);typeof(MainForm).GetMethod("RegisterKeys",Flags)!.Invoke(main,null);if(!ids.SequenceEqual(new[]{17}))throw new Exception("Registration id");Field<List<int>>(main,"hotkeys").Clear();typeof(MainForm).GetField("preview",Flags)!.SetValue(main,true);
            ((HotkeyBox)inputs["AudioM4aKey"]).ClearShortcut();settings.Save();if(new Settings(path).AudioM4aKey!="")throw new Exception("Clear persistence");
        });
        main.Close();
    }
}
