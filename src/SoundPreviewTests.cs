using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class SoundPreviewTests
{
    const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
    static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,Flags)!.GetValue(o)!;
    static void Pump(Task t){var end=DateTime.UtcNow.AddSeconds(10);while(!t.IsCompleted&&DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(5);}if(!t.IsCompleted)throw new Exception("Preview timeout");t.GetAwaiter().GetResult();}
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action a){try{L.Load("ko-KR");a();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"sound-preview-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string n)=>new(Path.Combine(directory,n+".ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        Dictionary<string,Control> UI(MainForm f)=>Field<Dictionary<string,Control>>(f,"inputs");
        Button Preview(MainForm f)=>UI(f)["ScreenshotSoundFile"].Parent!.Controls.OfType<Button>().Single(b=>b.Text==L.T("sound.preview"));
        Check("Chooser starts in selected relative or absolute file folder, restoring process working directory",()=>
        {
            using var f=new MainForm(Config("chooser"),preview:true);var input=UI(f)["ScreenshotSoundFile"];input.Text=@".\sound\shutter2.wav";using(var dialog=f.CreateScreenshotSoundFileDialog()){if(dialog.InitialDirectory!=Path.Combine(AppContext.BaseDirectory,"sound")||dialog.FileName!="shutter2.wav"||!dialog.RestoreDirectory)throw new Exception("Relative chooser folder");}
            string folder=Path.Combine(directory,"external");Directory.CreateDirectory(folder);input.Text=Path.Combine(folder,"gone.wav");using(var dialog=f.CreateScreenshotSoundFileDialog())if(dialog.InitialDirectory!=folder||dialog.FileName!="gone.wav")throw new Exception("Existing folder with missing file");input.Text=Path.Combine(directory,"missing-folder","no.wav");using(var dialog=f.CreateScreenshotSoundFileDialog())if(dialog.InitialDirectory!=Path.Combine(AppContext.BaseDirectory,"sound"))throw new Exception("Folder fallback");input.Text="";using(var dialog=f.CreateScreenshotSoundFileDialog())if(dialog.InitialDirectory!=Path.Combine(AppContext.BaseDirectory,"sound")||dialog.FileName!="")throw new Exception("Empty fallback");
        });
        foreach(bool enabled in new[]{false,true})Check("Preview independent of checkbox / no preference or INI change, enabled="+enabled,()=>
        {
            var s=Config("preview-"+enabled);s.ScreenshotSoundEnabled=enabled;s.Save();using var f=new MainForm(s,preview:true);f.Show();Application.DoEvents();var before=File.ReadAllBytes(s.ConfigPath);int count=0,automatic=0;f.previewSound.PlayOverride=_=>count++;f.captureSound.PlayOverride=_=>automatic++;Preview(f).PerformClick();Pump(f.SoundPreviewTask!);if(count!=1||automatic!=0||s.ScreenshotSoundEnabled!=enabled||!before.SequenceEqual(File.ReadAllBytes(s.ConfigPath))||s.ScreenshotSoundFile!=@".\sound\shutter2.wav")throw new Exception("Preview changed state or wrong player");f.Close();
        });
        Check("Preview follows current file; empty and missing paths do not play or change sound checkbox",()=>
        {
            using var f=new MainForm(Config("errors"),preview:true);f.Show();Application.DoEvents();var input=UI(f)["ScreenshotSoundFile"];var files=new List<string>();f.previewSound.PlayOverride=p=>files.Add(Path.GetFileName(p));foreach(string name in new[]{"shutter2.wav","shutter3.wav"}){input.Text=Path.Combine(AppContext.BaseDirectory,"sound",name);Preview(f).PerformClick();Pump(f.SoundPreviewTask!);}if(!files.SequenceEqual(new[]{"shutter2.wav","shutter3.wav"}))throw new Exception("Stale preview");input.Text="";Preview(f).PerformClick();Pump(f.SoundPreviewTask!);if(files.Count!=2||Field<string>(f,"statusDetails")!=L.T("sound.noFile"))throw new Exception("Empty preview");input.Text=Path.Combine(directory,"no-such.wav");Preview(f).PerformClick();Pump(f.SoundPreviewTask!);if(files.Count!=2||!Field<string>(f,"statusDetails").Contains("no-such.wav")||((CheckBox)UI(f)["ScreenshotSoundEnabled"]).Checked)throw new Exception("Missing preview/state");f.Close();
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check("Narrow path / three inline buttons / rightmost preview / top help text "+code,()=>
        {
            var s=Config("layout-"+code);s.Language=code;L.Load(code);using var f=new MainForm(s,preview:true);f.Show();Application.DoEvents();var path=UI(f)["ScreenshotSoundFile"];var row=path.Parent!;var buttons=row.Controls.OfType<Button>().ToArray();if(path.Width>=260||buttons.Length!=3||buttons.Last().Text!=L.T("sound.preview"))throw new Exception("Control arrangement");foreach(Control c in row.Controls)if(c.Right>row.ClientSize.Width||c is Button&&c.Top!=path.Top)throw new Exception("Wrapped/clipped controls");var panel=Field<MainSettingsPanel>(f,"panel");panel.ScrollControlIntoView(row);using(var bmp=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bmp,new Rectangle(Point.Empty,f.Size));bmp.Save(Path.Combine(directory,code+"-preview.png"));}using var help=new HelpService();var lines=HelpMarkdown.PlainText(help.Read("screenshot_sound","")).ReplaceLineEndings("\n").Split('\n',StringSplitOptions.RemoveEmptyEntries);if(code=="ko-KR"&&lines[1].Trim()!="WAV만 지원합니다. 재생이 빠릅니다")throw new Exception("Exact help line placement");f.Close();
        });
    }
}
