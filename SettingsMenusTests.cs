using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class SettingsMenusTests
{
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    static IEnumerable<Control> All(Control c)=>new[]{c}.Concat(c.Controls.Cast<Control>().SelectMany(All));
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,F)!.GetValue(o)!;
    static void Pump(int ms){long until=Environment.TickCount64+ms;while(Environment.TickCount64<until){Application.DoEvents();Thread.Sleep(5);}}
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr w,IntPtr l);
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        void Check(string name,Action action)
        {
            try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}
            File.WriteAllText(Path.Combine(root,"settings-menus-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        }
        Check("Click columns are Left/Middle/Right; enable switches are external and persist independently",()=>
        {
            using var editor=new MouseEffectEditor();editor.LoadOptions(new(Left:new(true),Right:new(false),Middle:new(true)));
            var buttons=All(editor).OfType<Button>().Where(b=>b.Name.StartsWith("clickSettings")).ToArray();
            if(!buttons.Select(b=>b.Name).SequenceEqual(new[]{"clickSettings0","clickSettings2","clickSettings1"})||buttons.Any(b=>!b.Text.Contains('\n')||b.Height<52))throw new Exception("Order/caption/height");
            var checks=All(editor).OfType<CheckBox>().Where(c=>c.Name.StartsWith("clickEnabled")).ToArray();if(checks.Length!=3)throw new Exception("External switches");
            All(editor).OfType<CheckBox>().Single(c=>c.Name=="clickEnabled1").Checked=true;
            All(editor).OfType<CheckBox>().Single(c=>c.Name=="clickEnabled0").Checked=false;
            var options=editor.ReadOptions();if(options.Click(0).Enabled||!options.Click(1).Enabled||!options.Click(2).Enabled)throw new Exception("Mapping");
            using var dialog=new MouseClickSettingsForm("Click",new(false));if(All(dialog).OfType<CheckBox>().Any())throw new Exception("Old enable checkbox remains");
        });
        Check("Individual preview waits duration + 500ms; manual click resets countdown",()=>
        {
            using var p=new MouseEffectSample{ClickOnly=true,Options=new(Left:new(true,DurationMs:1200))};
            long first=p.PreviewFrame(Stopwatch.GetTimestamp()).Clicks[0].Timestamp;
            if(p.PreviewFrame(first+Stopwatch.Frequency*1699/1000).Clicks[0].Timestamp!=first)throw new Exception("Early repeat");
            long next=first+Stopwatch.Frequency*1700/1000;if(p.PreviewFrame(next).Clicks[0].Timestamp!=next)throw new Exception("Late repeat");
            typeof(MouseEffectSample).GetMethod("OnMouseDown",F)!.Invoke(p,[new MouseEventArgs(MouseButtons.Left,1,10,10,0)]);
            long clicked=p.PreviewFrame(Stopwatch.GetTimestamp()).Clicks[0].Timestamp;if(clicked==next)throw new Exception("Manual click not immediate");
            if(p.PreviewFrame(clicked+Stopwatch.Frequency).Clicks[0].Timestamp!=clicked)throw new Exception("Manual countdown not reset");
        });
        Check("Webcam default overlay; hidden desktop preview does not hide settings canvas or change saved visibility",()=>
        {
            var s=new Settings(Path.Combine(root,"webcam.ini")){WebcamShowPreview=false};using var f=new EncoderSettingsForm(s);
            if(s.WebcamSaveMode!="Overlay"||!f.WebcamOverlay.Checked)throw new Exception("Default");
            var canvas=Field<WebcamCanvas>(f,"webcamCanvas");if(!canvas.ShowCamera||f.ReadWebcamOptions().Show)throw new Exception("Preview and visibility coupled");
            var row=All(f).Single(c=>c.Name=="webcamPreviewKeyRow");var label=row.Controls.OfType<Label>().Single();if(!label.Text.StartsWith("└ ")||label.Margin.Left!=TextRenderer.MeasureText("가",f.Font).Width)throw new Exception("Indent/prefix");
            if(All(f).Single(c=>c.Name=="webcamCropArea").Text!="자를(Crop)\n영역지정")throw new Exception("Crop caption");
        });
        Check("All application tooltip instances and menu fonts are 11pt; long tooltip text is measured",()=>
        {
            if(PopupFonts.Font.SizeInPoints!=11||PopupFonts.Font.Unit!=GraphicsUnit.Point)throw new Exception("Font unit");
            using var f=new MainForm(new Settings(Path.Combine(root,"tips.ini")),preview:true);var inputs=Field<Dictionary<string,Control>>(f,"inputs");
            if(!Field<ToolTip>(f,"recordHint").OwnerDraw)throw new Exception("Main tooltip");
            foreach(string key in new[]{"SystemAudio","Microphone","Webcam","Cursor"})
            {
                if(!Field<ToolTip>(inputs[key],"hint").OwnerDraw||inputs[key].ContextMenuStrip?.Font.SizeInPoints!=11)throw new Exception(key+" font");
            }
            var size=AppToolTip.Measure(string.Join("\n",Enumerable.Repeat("툴팁 크기 확인 / Tooltip text wraps without clipping",5)));if(size.Height<100||size.Width>740)throw new Exception("Tooltip sizing");
            f.BuildTargetMenu();var menu=Field<ContextMenuStrip>(f,"targetMenu");
            foreach(var item in menu.Items.OfType<ToolStripMenuItem>())if(item.Font.SizeInPoints!=11||item.Height<TextRenderer.MeasureText(item.Text,item.Font).Height)throw new Exception("Target height/font");
            var windows=menu.Items.OfType<ToolStripMenuItem>().Single(i=>i.Tag?.ToString()=="Window");typeof(MainForm).GetMethod("PopulateWindows",F)!.Invoke(f,[windows]);
            foreach(var item in windows.DropDownItems.OfType<ToolStripMenuItem>())if(item.Font.SizeInPoints!=11||item.GetPreferredSize(Size.Empty).Height<TextRenderer.MeasureText(item.Text,item.Font).Height)throw new Exception("Window submenu");
        });
        Check("Cursor context menu opens the Mouse tab",()=>
        {
            using var f=new MainForm(new Settings(Path.Combine(root,"mouse-menu.ini")),preview:true);f.Show();int tab=-1;
            using var close=new System.Windows.Forms.Timer{Interval=40};close.Tick+=(_,_)=>
            {
                var settings=Application.OpenForms.OfType<EncoderSettingsForm>().FirstOrDefault();if(settings is null)return;tab=settings.Tabs.SelectedIndex;using(var image=new Bitmap(settings.Width,settings.Height)){settings.DrawToBitmap(image,new(Point.Empty,settings.Size));image.Save(Path.Combine(root,"mouse-settings.png"));}settings.Close();
            };close.Start();
            var menu=Field<Dictionary<string,Control>>(f,"inputs")["Cursor"].ContextMenuStrip!;menu.Items.OfType<ToolStripMenuItem>().Single().PerformClick();close.Stop();if(tab!=3)throw new Exception("Wrong tab");f.Close();
        });
        Check("Repeated unrelated device messages do not reopen webcam or query formats",()=>
        {
            using var f=new EncoderSettingsForm(new Settings(Path.Combine(root,"stable.ini")){WebcamShowPreview=false});
            typeof(EncoderSettingsForm).GetField("webcamLoaded",F)!.SetValue(f,true);typeof(EncoderSettingsForm).GetField("webcamLoading",F)!.SetValue(f,true);
            f.CameraDeviceIdentity=()=>"stable-camera";f.CameraSettingsProbe=_=>false;
            f.WebcamDeviceList.Items.Add(new WebcamDevice("test","Test"));f.WebcamDeviceList.SelectedIndex=0;f.WebcamFormatList.Items.Add(new WebcamFormat("vcodec","mjpeg",640,480,"30"));f.WebcamFormatList.SelectedIndex=0;
            typeof(EncoderSettingsForm).GetField("webcamFormatsReady",F)!.SetValue(f,true);typeof(EncoderSettingsForm).GetField("webcamLoading",F)!.SetValue(f,false);
            int opened=0,disposed=0;f.WebcamPreviewFactory=(_,_,_,frame,_)=>{opened++;frame(new byte[480*360*4]);return new Preview(()=>disposed++);};
            f.Show();f.Tabs.SelectedIndex=2;Pump(50);int before=WebcamCatalog.FormatQueries;
            for(int i=0;i<4;i++){SendMessage(f.Handle,0x219,(IntPtr)7,IntPtr.Zero);Pump(460);}
            if(opened!=1||disposed!=0||WebcamCatalog.FormatQueries!=before||!Field<WebcamCanvas>(f,"webcamCanvas").ShowCamera)throw new Exception($"opened={opened}, disposed={disposed}");
            using var image=new Bitmap(f.Width,f.Height);f.DrawToBitmap(image,new(Point.Empty,f.Size));image.Save(Path.Combine(root,"webcam-settings.png"));f.Close();
        });
        Check("Click reset restores all three defaults while preserving cursor/highlight; save and cancel",()=>
        {
            var s=new Settings(Path.Combine(root,"reset-clicks.ini"));
            s.MouseEffects=new(175,true,83,12,34,56,65,new(true,120,7,9,8,7,80,900,"Disc","Shrink"),new(true,90,9,6,5,4,75,800,"Disc","None"),new(true,100,6,3,2,1,70,700,"Disc","Shrink"));
            var before=s.MouseEffects;var defaults=new MouseEffectOptions();
            using(var f=new EncoderSettingsForm(s))
            {
                f.Show();f.Tabs.SelectedIndex=3;Application.DoEvents();
                var reset=All(f).OfType<Button>().Single(b=>b.Name=="resetAllClickAnimations");reset.PerformClick();var value=f.MouseEditor.ReadOptions();
                var expected=before with{Left=defaults.Click(0),Right=defaults.Click(1),Middle=defaults.Click(2)};
                if(value!=expected||s.MouseEffects!=before)throw new Exception("Reset scope/cancel isolation");
                var right=All(f).Single(c=>c.Name=="clickSettings1");if(reset.PointToScreen(Point.Empty).X<=right.PointToScreen(Point.Empty).X||Math.Abs(reset.PointToScreen(Point.Empty).Y-right.PointToScreen(Point.Empty).Y)>1)throw new Exception("Reset button placement");
                f.SaveValues();
            }
            if(new Settings(s.ConfigPath).MouseEffects!=before with{Left=defaults.Click(0),Right=defaults.Click(1),Middle=defaults.Click(2)})throw new Exception("Saved defaults");
            s.MouseEffects=before;using(var f=new EncoderSettingsForm(s)){typeof(Button).GetMethod("OnClick",F)!.Invoke(All(f).OfType<Button>().Single(b=>b.Name=="resetAllClickAnimations"),[EventArgs.Empty]);f.Close();}if(s.MouseEffects!=before)throw new Exception("Cancel changed settings");
        });
        Check("Webcam reset clears Crop and effect strengths; preserves overlay and region settings until saved",()=>
        {
            var s=new Settings(Path.Combine(root,"reset-webcam.ini")){WebcamCropRegion=new(.2f,.1f,.4f,.6f),WebcamBlur=13,WebcamMosaic=24,WebcamSize=67,WebcamHeightSize=81,WebcamKeepAspect=false,WebcamBlurRegion=new(.1f,.2f,.3f,.4f),WebcamMosaicRegion=new(.2f,.3f,.4f,.5f)};
            using var f=new EncoderSettingsForm(s);var before=f.ReadWebcamOptions();
            typeof(Button).GetMethod("OnClick",F)!.Invoke(All(f).OfType<Button>().Single(b=>b.Name=="webcamResetCropEffects"),[EventArgs.Empty]);
            var after=f.ReadWebcamOptions();if((after.CropRegion??new RectangleF(0,0,1,1))!=new RectangleF(0,0,1,1)||after.Blur!=0||after.Mosaic!=0||after.Size!=before.Size||after.HeightSize!=before.HeightSize||after.BlurRegion!=before.BlurRegion||after.MosaicRegion!=before.MosaicRegion)throw new Exception("Reset scope");
            if(s.WebcamBlur!=13||s.WebcamCropRegion!=new RectangleF(.2f,.1f,.4f,.6f))throw new Exception("Settings changed before save");
            f.SaveValues();var loaded=new Settings(s.ConfigPath);if(loaded.WebcamCropRegion!=new RectangleF(0,0,1,1)||loaded.WebcamBlur!=0||loaded.WebcamMosaic!=0||loaded.WebcamSize!=67||loaded.WebcamHeightSize!=81)throw new Exception("Saved webcam reset");
        });
        Check("Target button and seven main entries are bold; secondary lists remain regular; shortened webcam notice",()=>
        {
            using var f=new MainForm(new Settings(Path.Combine(root,"bold.ini")),preview:true);f.BuildTargetMenu();
            var menu=Field<ContextMenuStrip>(f,"targetMenu");if(!Field<Button>(f,"targetButton").Font.Bold||menu.Items.Count!=7||menu.Items.OfType<ToolStripMenuItem>().Any(i=>!i.Font.Bold))throw new Exception("Top-level weight");
            foreach(var i in menu.Items.OfType<ToolStripMenuItem>())foreach(var child in i.DropDownItems.OfType<ToolStripMenuItem>())if(child.Font.Bold)throw new Exception("Secondary weight");
            var windows=menu.Items.OfType<ToolStripMenuItem>().Single(i=>i.Tag?.ToString()=="Window");typeof(MainForm).GetMethod("PopulateWindows",F)!.Invoke(f,[windows]);if(windows.DropDownItems.OfType<ToolStripMenuItem>().Any(i=>i.Font.Bold))throw new Exception("Window entries bold");
            if(L.T("webcam.onlyNotice")!="<웹캠만 녹화 상태>")throw new Exception("Notice");
        });
        Check("Automatic input format examples, MJPG tie preference and help",()=>
        {
            var formats=new[]{new WebcamFormat("vcodec","mjpeg",640,360,"30"),new WebcamFormat("vcodec","mjpeg",640,480,"30"),new WebcamFormat("pixel_format","yuyv422",640,480,"30")};
            if(WebcamFormatSelection.Choose(formats,new(600,300),30)!=formats[0]||WebcamFormatSelection.Choose(formats,new(300,400),30)!=formats[1])throw new Exception("Examples or tie preference");
            using var help=new HelpService();var text=help.Read("webcam_input_format","");if(!text.Contains("**자동 선택**")||!text.Contains("600 × 300")||!text.Contains("300 × 400")||!text.Contains("MJPG를 우선"))throw new Exception("Help missing");
        });
    }
    sealed class Preview(Action close):IWebcamPreview
    {
        public Task Completion=>Task.CompletedTask;
        public void Dispose()=>close();
    }
}
