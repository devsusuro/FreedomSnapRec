using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using System.Text.RegularExpressions;
namespace FreedomSnapRec;
internal static class PendingUpdateTests
{
    static readonly BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(MainForm f,string name)=>(T)typeof(MainForm).GetField(name,Flags)!.GetValue(f)!;
    static void Call(MainForm f,string name)=>typeof(MainForm).GetMethod(name,Flags)!.Invoke(f,null);
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action test)
        {try{L.Load("ko-KR");test();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}finally{L.Load("ko-KR");}File.WriteAllText(Path.Combine(directory,"pending-update-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        Check("Cursor off in new and missing-field profiles / explicit user choices preserved",()=>
        {
            var s=Config("cursor");if(s.Cursor)throw new Exception("New default");
            File.WriteAllText(s.ConfigPath,"[Recorder]\nFps=60\n");if(new Settings(s.ConfigPath).Cursor)throw new Exception("Missing cursor default");
            s.Cursor=true;s.Save();if(!new Settings(s.ConfigPath).Cursor)throw new Exception("Explicit on lost");
            s.Cursor=false;s.Save();if(new Settings(s.ConfigPath).Cursor)throw new Exception("Explicit off lost");
        });
        Check("Rectangle restored visibly after display/audio / movement and Shift resize / restart while display selected",()=>
        {
            var s=Config("rectangle");s.Area=new Rectangle(110,170,500,302);
            using(var form=new MainForm(s)){form.ShowInTaskbar=false;form.Show();Application.DoEvents();
                var area=Field<AreaForm>(form,"area");area.SetArea(new Rectangle(123,181,512,304));var expected=area.CaptureArea;
                form.SelectDisplay(Screen.AllScreens[0].DeviceName);Application.DoEvents();if(area.Visible)throw new Exception("Display overlay visible");
                Call(form,"UseCustomArea");Application.DoEvents();if(!area.Visible||area.CaptureArea!=expected||area.FixedArea||area.MovementLocked)throw new Exception("Restore geometry/visibility/interaction");
                typeof(Control).GetMethod("OnKeyDown",Flags)!.Invoke(area,new object[]{new KeyEventArgs(Keys.Right)});typeof(Control).GetMethod("OnKeyUp",Flags)!.Invoke(area,new object[]{new KeyEventArgs(Keys.Right)});
                if(area.CaptureArea.X!=expected.X+1)throw new Exception("Move");
                typeof(Control).GetMethod("OnKeyDown",Flags)!.Invoke(area,new object[]{new KeyEventArgs(Keys.Shift|Keys.Down)});typeof(Control).GetMethod("OnKeyUp",Flags)!.Invoke(area,new object[]{new KeyEventArgs(Keys.Down)});
                expected=area.CaptureArea;if(expected.Height!=305)throw new Exception("Resize");
                form.SelectAudioOnly("MP3");Call(form,"UseCustomArea");if(area.CaptureArea!=expected||!area.Visible)throw new Exception("Audio round trip");
                form.SelectDisplay(Screen.AllScreens[0].DeviceName);s.Save();form.Close();
            }
            var restored=new Settings(s.ConfigPath);if(restored.RectangleArea!=new Rectangle(124,181,512,305))throw new Exception("Remembered INI");
            using var again=new MainForm(restored);again.ShowInTaskbar=false;again.Show();Call(again,"UseCustomArea");Application.DoEvents();
            if(Field<AreaForm>(again,"area").CaptureArea!=restored.RectangleArea||!Field<AreaForm>(again,"area").Visible)throw new Exception("Restart restore");again.Close();
        });
        Check("MPEG4 label / automatic CPU for each HW vendor / canonical saved codec / language switch",()=>
        {
            var s=Config("mpeg4");s.EncodingMode="Direct";
            using var form=new MainForm(s,preview:true);form.Show();var inputs=Field<Dictionary<string,Control>>(form,"inputs");var codec=(ComboBox)inputs["Codec"];var encoder=(ComboBox)inputs["DirectEncoder"];
            for(int vendor=1;vendor<=3;vendor++)
            {
                codec.SelectedItem="H264";encoder.SelectedIndex=vendor;codec.SelectedItem="MPEG4";Application.DoEvents();
                if(encoder.SelectedIndex!=0||codec.GetItemText(codec.SelectedItem)!="MPEG4 (SW)"||!Field<Label>(form,"status").Text.Contains("CPU"))throw new Exception("MPEG4 transition "+vendor);
                encoder.SelectedIndex=vendor;if(encoder.SelectedIndex!=0)throw new Exception("HW reselected with MPEG4");
            }
            Call(form,"ReadSettings");if(new Settings(s.ConfigPath).Codec!="MPEG4"||new Settings(s.ConfigPath).DirectEncoder!="CPU")throw new Exception("Canonical INI");
            Field<ComboBox>(form,"languageSelector").SelectedIndex=1;if(codec.GetItemText(codec.SelectedItem)!="MPEG4 (SW)"||encoder.SelectedIndex!=0)throw new Exception("Language switch");form.Close();
        });

    }
}
