using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class PendingSettingsTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(MainForm form,string key)=>(T)typeof(MainForm).GetField(key,Flags)!.GetValue(form)!;
    static void Call(MainForm form,string key)=>typeof(MainForm).GetMethod(key,Flags)!.Invoke(form,null);
    static Dictionary<string,Control> Inputs(MainForm form)=>Field<Dictionary<string,Control>>(form,"inputs");
    static void AssertState(MainForm form,bool dirty)
    {
        var button=Field<Button>(form,"saveButton");
        if(form.HasPendingSettings!=dirty||button.Enabled!=dirty)throw new Exception($"Dirty state mismatch: {form.HasPendingSettings}/{button.Enabled}");
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{L.Load("ko-KR");action();results.Add(new{name,passed=true});}catch(Exception e){Environment.ExitCode=1;results.Add(new{name,passed=false,error=e.ToString()});}}
        string Folder(string name){string f=Path.Combine(directory,name);Directory.CreateDirectory(f);return f;}
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        Check("Only the current default profile is used; obsolete profile names are ignored",()=>
        {
            string folder=Folder("current-profile");
            File.WriteAllText(Path.Combine(folder,"recorder.ini"),"[Recorder]\nQuality=87\n");
            File.WriteAllText(Path.Combine(folder,"Susurocut.ini"),"[Recorder]\nQuality=86\n");
            string path=ProfilePaths.Resolve([],folder);
            if(Path.GetFileName(path)!="FreedomSnapRec.ini"||File.Exists(path)||new Settings(path).Quality!=60)throw new Exception("Obsolete profile imported");
            File.WriteAllText(path,"[Recorder]\nQuality=73\n");
            if(new Settings(path).Quality!=73)throw new Exception("Current profile not read");
            File.Delete(path);if(File.Exists(ProfilePaths.Resolve([],folder)))throw new Exception("Deleted profile revived");
            string custom=Path.Combine(folder,"custom.ini");
            if(ProfilePaths.Resolve(["--config",custom],folder)!=custom||!File.Exists(Path.Combine(folder,"recorder.ini")))throw new Exception("Custom profile path changed");
        });
        Check("Clean startup / numeric, checkbox, editable combo changes / undo / successful save",()=>
        {
            var s=Config("changes");using var form=new MainForm(s,preview:true);form.Show();Application.DoEvents();var ui=Inputs(form);AssertState(form,false);
            var fps=(NumericUpDown)ui["Fps"];fps.Value=61;AssertState(form,true);fps.Value=60;AssertState(form,false);
            var cursor=(CheckBox)ui["Cursor"];cursor.Checked=true;AssertState(form,true);cursor.Checked=false;AssertState(form,false);
            var quality=(QualityPicker)ui["Quality"];quality.Text="87";AssertState(form,true);Field<Button>(form,"saveButton").PerformClick();AssertState(form,false);if(new Settings(s.ConfigPath).Quality!=87)throw new Exception("Unsaved quality");
            quality.Text="";AssertState(form,true);quality.Text="87";AssertState(form,false);form.Close();
        });
        Check("Shortcut, start-minimized and sound edits wait for explicit INI save",()=>
        {
            var s=Config("partial");using var form=new MainForm(s,preview:true);form.Show();Application.DoEvents();var ui=Inputs(form);((NumericUpDown)ui["Fps"]).Value=61;
            form.CommitShortcut("PauseKey","Ctrl+Alt+F12");AssertState(form,true);
            ((CheckBox)ui["StartMinimized"]).Checked=true;AssertState(form,true);
            ((CheckBox)ui["ScreenshotSoundEnabled"]).Checked=true;AssertState(form,true);
            if(File.Exists(s.ConfigPath))throw new Exception("Profile was written before Save");
            Field<Button>(form,"saveButton").PerformClick();AssertState(form,false);
            var disk=new Settings(s.ConfigPath);if(disk.Fps!=61||disk.PauseKey!="Ctrl+Alt+F12"||!disk.StartMinimized||!disk.ScreenshotSoundEnabled)throw new Exception("Settings missing from INI");form.Close();
        });
        Check("Path normalization / manual folder edit / capture-area changes remain pending",()=>
        {
            var s=Config("paths");s.OutputFolder=Folder("recordings");using var form=new MainForm(s,preview:true);form.Show();Application.DoEvents();var ui=Inputs(form);AssertState(form,false);
            ui["OutputFolder"].Text=s.OutputFolder+Path.DirectorySeparatorChar;AssertState(form,false);ui["OutputFolder"].Text=Folder("other");AssertState(form,true);ui["OutputFolder"].Text=s.OutputFolder;AssertState(form,false);
            // SetArea intentionally establishes a notification baseline. Move the
            // actual window instead, as a user drag does, then notify its owner.
            var area=Field<AreaForm>(form,"area");area.Left+=1;typeof(AreaForm).GetMethod("Notify",Flags)!.Invoke(area,null);AssertState(form,true);
            area.Left-=1;typeof(AreaForm).GetMethod("Notify",Flags)!.Invoke(area,null);AssertState(form,false);form.Close();
        });
        Check("Loading an advanced-only recording preset can be undone and saved",()=>
        {
            var s=Config("advanced-preset");using var form=new MainForm(s,preview:true);form.Show();Application.DoEvents();
            Call(form,"SaveSettings");var saved=new Settings(s.ConfigPath);
            var original=RecordingPreset.Capture("original",saved);
            saved.EncoderQueueMemoryMB=256;
            var updated=RecordingPreset.Capture("updated",saved);
            form.ApplyRecordingPreset(updated);AssertState(form,true);
            form.ApplyRecordingPreset(original);AssertState(form,false);
            form.ApplyRecordingPreset(updated);Field<Button>(form,"saveButton").PerformClick();AssertState(form,false);
            if(new Settings(s.ConfigPath).EncoderQueueMemoryMB!=256)throw new Exception("Advanced preset change did not reach INI");
            form.Close();
        });
        Check("Failed disk save keeps dirty state and does not advance saved baseline",()=>
        {
            var s=Config("failed");using var form=new MainForm(s,preview:true);form.Show();Application.DoEvents();Directory.CreateDirectory(s.ConfigPath);((NumericUpDown)Inputs(form)["Fps"]).Value=61;
            try{Call(form,"SaveSettings");throw new Exception("Save unexpectedly succeeded");}catch(TargetInvocationException e) when(e.InnerException is IOException or UnauthorizedAccessException){}
            AssertState(form,true);Directory.Delete(s.ConfigPath);Call(form,"SaveSettings");AssertState(form,false);form.Close();
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": save height, unchanged neighbors, centered stacked language, cancelled shortcut title absent",()=>
        {
            var s=Config("layout-"+code);s.Language=code;using var form=new MainForm(s,preview:true);form.Show();Application.DoEvents();var ui=Inputs(form);var button=Field<Button>(form,"saveButton");var row=Field<Panel>(form,"settingsRow");var selector=Field<ComboBox>(form,"languageSelector");var label=row.Controls.OfType<Label>().Single();var info=Field<Button>(form,"infoButton");var help=row.Controls.OfType<Button>().Single(b=>b.Tag?.ToString()=="settings_saving");
            if(button.Text!=L.T("save.changedLabel")||button.Height!=48||button.Top!=0||!row.ClientRectangle.Contains(button.Bounds))throw new Exception("Save dimensions");
            int width=TextRenderer.MeasureText(L.T("ui.060").ReplaceLineEndings(" "),button.Font).Width+16;
            if(button.Width!=width||help.Left!=width+6||help.Top!=button.Top||ui["StartMinimized"].Left<help.Right||info.Right!=row.ClientSize.Width||info.Top!=0)throw new Exception("Save row overlap or alignment");
            if(selector.Top<=label.Bottom||Math.Abs((selector.Left*2+selector.Width)-(label.Left*2+label.Width))>1||!row.ClientRectangle.Contains(selector.Bounds)||label.Left<ui["StartMinimized"].Right||label.Right>info.Left)throw new Exception("Language alignment");
            if(code=="ko-KR"&&ui["ActiveWindowScreenshotKey"].Parent!.Controls.OfType<Label>().Single().Text!="활성화된 창, 프레임까지 캡쳐 단축키")throw new Exception("Active-window label");
            if(ui["ScreenshotKey"].Parent!.Controls.OfType<Label>().Single().Text!=L.T("screenshot.hotkey"))throw new Exception("Cancelled label removal applied");
            using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(directory,code+"-clean.png"));}
            ((NumericUpDown)ui["Fps"]).Value=61;using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(directory,code+"-pending.png"));}form.Close();
        });
        Check("Help identifies explicit save and exit as INI save points",()=>
        {
            L.Load("ko-KR");using var help=new HelpService();string text=help.Read("settings_saving","").ReplaceLineEndings("\n");
            if(!text.Contains("변경된 설정 저장")||!text.Contains("프로그램 종료")||!text.Contains("--config"))throw new Exception("INI save or profile help missing");
        });
        File.WriteAllText(Path.Combine(directory,"pending-settings-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
}
