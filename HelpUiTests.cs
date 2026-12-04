using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class HelpUiTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object obj,string name)=>(T)obj.GetType().GetField(name,Flags)!.GetValue(obj)!;
    sealed class TestSession : IRecordingSession
    {
        public bool Active{get;set;} public bool Paused{get;set;} public bool Finalizing=>false; public int Frames=>0;public TimeSpan Elapsed=>TimeSpan.Zero;
        public event Action<string>? Message {add{} remove{}} public event Action<bool,string>? Completed {add{} remove{}}
        public void Start(){}public void Stop(){}public void TogglePause(){}public void MoveArea(Rectangle area){}public void Dispose(){}
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}}
        foreach(var code in new[]{"ko-KR","en-US"})Check(code+": format buttons, codec transitions, hardware position and separate linked help",()=>
        {
            var settings=new Settings(Path.Combine(directory,code+".ini")){Language=code,Container="avi",StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
            using var form=new MainForm(settings,preview:true);form.Show();Application.DoEvents();
            var inputs=Field<Dictionary<string,Control>>(form,"inputs");var container=(ComboBox)inputs["Container"];
            var radios=container.Parent!.Controls.OfType<RadioButton>().ToArray();
            if(container.Visible||radios.Length!=3||radios.Single(x=>x.Checked).Tag?.ToString()!="avi")throw new Exception("Initial format / INI");
            radios.Single(x=>x.Tag?.ToString()=="mkv").Checked=true;if(container.Text!="mkv")throw new Exception("Radio value");
            var codec=(ComboBox)inputs["Codec"];codec.SelectedItem="FFV1";if(container.Text!="mkv")throw new Exception("Lossless MKV");
            codec.SelectedItem="HEVC";if(container.Text!="mp4"||radios.Single(x=>x.Checked).Text!="MP4")throw new Exception("Standard codec MP4");
            radios.Single(x=>x.Text=="AVI").Checked=true;codec.SelectedItem="H264";if(container.Text!="mp4")throw new Exception("Standard to standard MP4");
            container.Enabled=false;if(radios.Any(x=>x.Enabled))throw new Exception("Busy formats enabled");container.Enabled=true;
            var panel=Field<FlowLayoutPanel>(form,"panel");
            if(panel.Controls.GetChildIndex(inputs["Hardware"].Parent!)!=panel.Controls.GetChildIndex(inputs["CaptureApi"].Parent!)-1)throw new Exception("Hardware row position");
            var auto=Field<RadioButton>(form,"automatic");if(!auto.Parent!.Controls.OfType<Button>().Any(x=>x.Text=="?"))throw new Exception("Mode help missing");
            using var help=new HelpService();string mode=help.Read("encoding_mode","");if(!mode.Contains("https://learn.microsoft.com/")||!mode.Contains("Media Foundation"))throw new Exception("Mode help contents");
            string direct=help.Read("direct_encoding","");if(direct.Contains(code=="ko-KR"?"\n선택 방식\n":code=="en-US"?"\nSelection modes\n":"\n方式\n"))throw new Exception("Mode section duplicated");
            if(!help.Read("video_codec","").Contains("PotPlayer"))throw new Exception("Player note");
            using var text=HelpService.CreateHelpText(mode);if(!text.DetectUrls||!text.ReadOnly||!text.Text.Contains("\n"))throw new Exception("Linked help control");
            var pause=Field<PauseButton>(form,"pause");var point=pause.PointToScreen(new Point(20,20));pause.UpdateDisabledHint(point,true,1000);pause.UpdateDisabledHint(point,true,1600);
            if(!Field<bool>(pause,"hoverShown"))throw new Exception("Disabled pause hint not shown");
            pause.UpdateDisabledHint(point,false,1700);if(Field<bool>(pause,"hoverShown"))throw new Exception("Inactive owner hint not hidden");
            var rec=Field<Button>(form,"record");var tip=Field<ToolTip>(form,"recordHint");if(tip.GetToolTip(rec)!=L.T("record.startHint"))throw new Exception("Idle record hint");
            var session=new TestSession{Active=true};typeof(MainForm).GetField("session",Flags)!.SetValue(form,session);
            void Refresh()=>typeof(MainForm).GetMethod("UpdateRecordingVisual",Flags)!.Invoke(form,null);
            Refresh();if(tip.GetToolTip(rec)!=L.T("record.stopHint"))throw new Exception("Recording stop hint");
            session.Paused=true;Refresh();if(tip.GetToolTip(rec)!=L.T("record.stopHint"))throw new Exception("Paused stop hint");
            session.Active=false;Refresh();
            using var image=new Bitmap(form.Width,form.Height);form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(directory,code+".png"));
            panel.ScrollControlIntoView(inputs["Hardware"].Parent!);Application.DoEvents();
            using var lower=new Bitmap(form.Width,form.Height);form.DrawToBitmap(lower,new Rectangle(Point.Empty,form.Size));lower.Save(Path.Combine(directory,code+"-lower.png"));form.Close();
        });
        File.WriteAllText(Path.Combine(directory,"help-ui-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
}
