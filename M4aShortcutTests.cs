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
        Check("M4A defaults empty; F1-F5/F9-F12 defaults; INI roundtrip",()=>
        {
            if(settings.AudioM4aKey!=""||settings.LocalAudioM4aKey!="")throw new Exception("Default");
            for(int i=0;i<9;i++)if((string)typeof(Settings).GetField(MainForm.LocalTargetShortcutKeys[i])!.GetValue(settings)! != "F"+(i<5?i+1:i+4))throw new Exception("Legacy default shifted");
            settings.AudioM4aKey="Ctrl+Alt+F12";settings.LocalAudioM4aKey="Ctrl+F12";settings.Save();var loaded=new Settings(path);if(loaded.AudioM4aKey!=settings.AudioM4aKey||loaded.LocalAudioM4aKey!=settings.LocalAudioM4aKey)throw new Exception("Roundtrip");
        });
        using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();main.ShortcutNotice=_=>{};
        var inputs=Field<Dictionary<string,Control>>(main,"inputs");
        Check("Eleven rows per scope; M4A directly above MP3; borrowed fields survive closing",()=>
        {
            using(var dialog=main.CreateTargetShortcutDialog())
            {
                dialog.Show();Application.DoEvents();
                foreach(var pair in new[]{("LocalAudioM4aKey","LocalAudioMp3Key"),("AudioM4aKey","AudioMp3Key")})
                {
                    var a=inputs[pair.Item1];var b=inputs[pair.Item2];if(a.FindForm()!=dialog||b.Parent!.Parent!.Controls.GetChildIndex(b.Parent)!=a.Parent!.Parent!.Controls.GetChildIndex(a.Parent)+1)throw new Exception("Row order");
                }
                using var image=new Bitmap(dialog.Width,dialog.Height);dialog.DrawToBitmap(image,new Rectangle(Point.Empty,dialog.Size));image.Save(Path.Combine(directory,"shortcuts.png"));dialog.Close();
            }
            if(inputs["AudioM4aKey"].IsDisposed||inputs["LocalAudioM4aKey"].Parent!=null)throw new Exception("Borrowed field lifetime");
        });
        Check("Local selects AAC/M4A; F5 remains MP3; global id17 dispatches M4A",()=>
        {
            if(!main.HandleFunctionKey(Keys.Control|Keys.F12)||settings.CaptureTarget!="Audio"||settings.AudioCodec!="AAC")throw new Exception("Local M4A");
            main.HandleFunctionKey(Keys.F5);if(settings.AudioCodec!="MP3")throw new Exception("F5 shifted");
            var message=Message.Create(main.Handle,0x312,(IntPtr)17,IntPtr.Zero);typeof(MainForm).GetMethod("WndProc",Flags)!.Invoke(main,new object[]{message});if(settings.AudioCodec!="AAC")throw new Exception("Global M4A");
            main.BuildTargetMenu();if(!Field<ContextMenuStrip>(main,"targetMenu").Items[5].Text!.Contains("Ctrl+F12"))throw new Exception("Menu hint");
        });
        Check("M4A participates in duplicate clearing and registration; key clear saved",()=>
        {
            main.CommitShortcut("LocalAudioM4aKey","F5");if(settings.LocalAudioMp3Key!=""||new Settings(path).LocalAudioM4aKey!="F5")throw new Exception("Duplicate");
            main.CommitShortcut("AudioM4aKey","F5");if(settings.LocalAudioM4aKey!="")throw new Exception("Cross scope duplicate");
            var ids=new List<int>();main.RegisterHotkey=(h,id,m,k)=>{ids.Add(id);return true;};main.HotkeyFailureNotice=_=>{};
            typeof(MainForm).GetField("preview",Flags)!.SetValue(main,false);typeof(MainForm).GetMethod("RegisterKeys",Flags)!.Invoke(main,null);if(!ids.SequenceEqual(new[]{17}))throw new Exception("Registration id");Field<List<int>>(main,"hotkeys").Clear();typeof(MainForm).GetField("preview",Flags)!.SetValue(main,true);
            ((HotkeyBox)inputs["AudioM4aKey"]).ClearShortcut();if(new Settings(path).AudioM4aKey!="")throw new Exception("Clear persistence");
        });
        main.Close();
    }
}
