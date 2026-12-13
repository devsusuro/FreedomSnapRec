using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class PendingUiTests
{
    const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
    static T Field<T>(object obj,string name)=>(T)obj.GetType().GetField(name,Flags)!.GetValue(obj)!;
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action test){try{test();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}}
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        Check("Start minimized defaults off / immediate INI save / language switch preserves checked state",()=>
        {
            var settings=Config("persist");if(settings.StartMinimized)throw new Exception("Default");using var form=new MainForm(settings,preview:true);form.Show();Application.DoEvents();
            var inputs=Field<Dictionary<string,Control>>(form,"inputs");var check=(CheckBox)inputs["StartMinimized"];check.Checked=true;if(!new Settings(settings.ConfigPath).StartMinimized)throw new Exception("Save");
            Field<ComboBox>(form,"languageSelector").SelectedIndex=1;if(!check.Checked||check.Text!="Start minimized")throw new Exception("Translation reset");check.Checked=false;if(new Settings(settings.ConfigPath).StartMinimized)throw new Exception("Clear");form.Close();
        });
        foreach(bool compact in new[]{false,true})Check("Minimized startup / restore / compact="+compact,()=>
        {
            var settings=Config("min-"+compact);settings.StartMinimized=true;settings.CompactWindow=compact;
            using var form=new MainForm(settings,preview:true);typeof(MainForm).GetMethod("ApplyStartupMinimized",Flags)!.Invoke(form,null);
            form.Show();Application.DoEvents();if(form.WindowState!=FormWindowState.Minimized||!Field<bool>(form,"startupAreaDeferred")||Field<AreaForm>(form,"area").Visible)throw new Exception("Startup state");
            form.WindowState=FormWindowState.Normal;Application.DoEvents();if(Field<bool>(form,"startupAreaDeferred")||form.WindowState!=FormWindowState.Normal)throw new Exception("Restore state");
            typeof(MainForm).GetMethod("SaveWindowState",Flags)!.Invoke(form,null);if(settings.WindowWidth<635||settings.WindowHeight<420)throw new Exception("Saved minimized bounds");form.Close();
        });
        foreach(var language in new[]{"ko-KR","en-US"})Check(language+": layout / inline help / labels",()=>
        {
            var settings=Config("layout-"+language);settings.Language=language;using var form=new MainForm(settings,preview:true);form.Show();Application.DoEvents();
            var inputs=Field<Dictionary<string,Control>>(form,"inputs");var selector=Field<ComboBox>(form,"languageSelector");var minimize=inputs["StartMinimized"];var languageLabel=selector.Parent!.Controls.OfType<Label>().Single();
            if(selector.Width!=75||selector.Right>=Field<Button>(form,"infoButton").Left||minimize.Right>languageLabel.Left||selector.Top<=languageLabel.Bottom||Math.Abs((selector.Left*2+selector.Width)-(languageLabel.Left*2+languageLabel.Width))>1)throw new Exception("Language layout");
            if(TextRenderer.MeasureText(languageLabel.Text,languageLabel.Font).Width>languageLabel.Width)throw new Exception("Language label clipped");
            var row=inputs["Container"].Parent!;
            var items=row.Controls.Cast<Control>().Where(x=>x!=inputs["Container"]&&x is not Panel).OrderBy(x=>x.Left).ToArray();
            foreach(var item in items)if(item.Right>row.ClientSize.Width||item.Top>6)throw new Exception("Wrapped/clipped "+item.Text);
            for(int i=1;i<items.Length;i++)if(items[i].Left<items[i-1].Right)throw new Exception("Overlap");
            if(row.Controls.OfType<Button>().Count()!=1)throw new Exception("Help/right alignment");
            if(inputs["Codec"].Left!=103||row.Controls.OfType<RadioButton>().First().Left!=103)throw new Exception("Choices not moved left");
            if(inputs["ScreenshotKey"].Parent!.Controls.OfType<Label>().Single().Text!=L.T("screenshot.hotkey"))throw new Exception("Shortcut label");
            using var help=new HelpService();var note=help.Read("capture_method","");if(!note.Contains(language=="ko-KR"?"살짝":language=="en-US"?"slightly":"わずか"))throw new Exception("WGC wording");
            using var image=new Bitmap(form.Width,form.Height);form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(directory,language+".png"));form.Close();
        });
        File.WriteAllText(Path.Combine(directory,"pending-ui-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
}
