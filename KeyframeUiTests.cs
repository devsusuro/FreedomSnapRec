using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class KeyframeUiTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,Flags)!.GetValue(o)!;
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}finally{L.Load("ko-KR");}}
        Settings Config(string name,string code="ko-KR")=>new(Path.Combine(directory,name+".ini")){Language=code,EncodingMode="Direct",DirectEncoder="CPU",Codec="H264",Fps=60,KeyframeInterval=1,KeyframeUnit="Seconds",StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        Check("Unit arithmetic / configured FPS / rounding / zero / bounds",()=>
        {
            decimal Convert(decimal value,int fps,bool frames)=>KeyframeOptions.ConvertUnit(value,fps,frames,100000,out _);
            if(Convert(1,60,true)!=60||Convert(1,90,true)!=90||Convert(120,60,false)!=2||Convert(60,90,false)!=.667m||Convert(0,60,true)!=0||Convert(0,60,false)!=0||Convert(.025m,60,true)!=2||Convert(.001m,60,true)!=1)throw new Exception("Conversion mismatch");
            if(KeyframeOptions.ConvertUnit(100000,240,true,100000,out bool limited)!=100000||!limited)throw new Exception("Maximum not enforced");
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": English-width one-line label / button conversion / language stability / saved values / help",()=>
        {
            var settings=Config(code,code);using var form=new MainForm(settings,preview:true);form.ShowInTaskbar=false;form.Show();Application.DoEvents();
            var inputs=Field<Dictionary<string,Control>>(form,"inputs");var number=(NumericUpDown)inputs["KeyframeInterval"];var unit=(ComboBox)inputs["KeyframeUnit"];var right=number.Parent!;var table=right.Parent!;var label=table.Controls.OfType<Label>().Single();
            void Layout()
            {
                table.PerformLayout();Application.DoEvents();
                int needed=TextRenderer.MeasureText(label.Text,label.Font,Size.Empty,TextFormatFlags.SingleLine).Width;
                int reference=TextRenderer.MeasureText(L.ReferenceText("en-US","ui.029","Keyframe interval (0: Auto)"),label.Font,Size.Empty,TextFormatFlags.SingleLine).Width+8;
                if(label.Width<needed||label.Right>right.Left||right.Left>reference+12)throw new Exception($"Label/left alignment: {label.Bounds}, {right.Bounds}, text {needed}");
                var visible=right.Controls.Cast<Control>().Where(c=>c.Visible).OrderBy(c=>c.Left).ToArray();for(int i=1;i<visible.Length;i++)if(visible[i-1].Right>visible[i].Left)throw new Exception("Right-side controls overlap");
            }
            Layout();var buttons=right.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<RadioButton>().ToArray();
            if(number.Value!=1||!buttons[0].Checked)throw new Exception("Loaded value converted unexpectedly");buttons[1].Checked=true;if(number.Value!=60||unit.SelectedIndex!=1||number.DecimalPlaces!=0)throw new Exception("Seconds to frames");buttons[0].Checked=true;if(number.Value!=1||number.DecimalPlaces!=3)throw new Exception("Frames to seconds");
            ((NumericUpDown)inputs["Fps"]).Value=90;buttons[1].Checked=true;if(number.Value!=90)throw new Exception("Configured FPS ignored");
            var language=Field<ComboBox>(form,"languageSelector");language.SelectedIndex=code=="ko-KR"?1:0;Layout();if(number.Value!=90||unit.SelectedIndex!=1)throw new Exception("Language switch converted value");language.SelectedIndex=code=="ko-KR"?0:1;Layout();
            typeof(MainForm).GetMethod("ReadSettings",Flags)!.Invoke(form,null);var restored=new Settings(settings.ConfigPath);if(restored.KeyframeInterval!=90||restored.KeyframeUnit!="Frames")throw new Exception("Converted values not saved");
            number.Value=0;buttons[0].Checked=true;if(number.Value!=0)throw new Exception("Automatic changed");
            using var help=new HelpService();string text=help.Read("keyframe","");string heading=code=="ko-KR"?"**키프레임이란?**":"**What is a keyframe?**";string warning=code=="ko-KR"?"**가변 FPS에서는** 1초 : 60프레임 이 서로 보장되지 않습니다.":"**With variable FPS,** 1 second and 60 frames do not necessarily correspond.";
            if(!text.Contains("\r\n\r\n"+warning+"\r\n\r\n"+heading)||text.Contains("does not automatically convert")||text.Contains("자동 환산하지 않습니다"))throw new Exception("Help wording/spacing");
            number.Value=1;Field<MainSettingsPanel>(form,"panel").ScrollControlIntoView(table);form.Refresh();Application.DoEvents();using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(directory,code+"-keyframe.png"));}form.Close();
        });
        Check("CPU HEVC automatic Frames only for positive VFR / HW, fixed FPS and zero preserved / no repeat notices",()=>
        {
            var settings=Config("policy");settings.Fps=90;using var form=new MainForm(settings,preview:true);var notices=new List<string>();form.KeyframeAdjustmentNotice=notices.Add;form.ShowInTaskbar=false;form.Show();Application.DoEvents();
            var inputs=Field<Dictionary<string,Control>>(form,"inputs");var codec=(ComboBox)inputs["Codec"];var encoder=(ComboBox)inputs["DirectEncoder"];var unit=(ComboBox)inputs["KeyframeUnit"];var number=(NumericUpDown)inputs["KeyframeInterval"];var fixedFps=(CheckBox)inputs["FixedFps"];
            codec.SelectedItem="HEVC";if(unit.SelectedIndex!=1||number.Value!=90||notices.Count!=1)throw new Exception("Codec change not normalized");
            typeof(MainForm).GetMethod("UpdateEncoderChoice",Flags)!.Invoke(form,null);if(notices.Count!=1)throw new Exception("Repeated notice");
            encoder.SelectedIndex=1;unit.SelectedIndex=0;if(unit.SelectedIndex!=0||number.Value!=1||notices.Count!=1)throw new Exception("GPU seconds changed");encoder.SelectedIndex=0;if(unit.SelectedIndex!=1||notices.Count!=2)throw new Exception("CPU selection not normalized");
            fixedFps.Checked=true;unit.SelectedIndex=0;if(unit.SelectedIndex!=0||number.Value!=1||notices.Count!=2)throw new Exception("Fixed FPS changed");fixedFps.Checked=false;if(unit.SelectedIndex!=1||number.Value!=90||notices.Count!=3)throw new Exception("VFR toggle not normalized");
            number.Value=0;unit.SelectedIndex=0;if(unit.SelectedIndex!=0||number.Value!=0||notices.Count!=3)throw new Exception("Automatic changed");number.Value=2;if(unit.SelectedIndex!=1||number.Value!=180||notices.Count!=4)throw new Exception("Positive interval not normalized");
            var snapshot=form.PreflightSettings()!;KeyframeOptions.Validate(snapshot);if(snapshot.KeyframeUnit!="Frames"||!DirectEncoderOptions.Build(snapshot).Any(s=>s.Contains("period=180")))throw new Exception("Invalid encoder options after normalization");
            DirectEncoderOptions.Check(snapshot).GetAwaiter().GetResult();
            Field<RadioButton>(form,"automatic").Checked=true;unit.SelectedIndex=0;if(unit.SelectedIndex!=0||notices.Count!=4)throw new Exception("Windows automatic path modified");form.Close();
        });
        Check("Existing unsupported CPU HEVC profile corrected on show without rewriting INI",()=>
        {
            var settings=Config("existing");settings.Codec="HEVC";settings.KeyframeInterval=2;settings.Save();var original=File.ReadAllBytes(settings.ConfigPath);using var form=new MainForm(settings,preview:true);int notices=0;form.KeyframeAdjustmentNotice=s=>notices++;form.ShowInTaskbar=false;form.Show();Application.DoEvents();
            var inputs=Field<Dictionary<string,Control>>(form,"inputs");if(((ComboBox)inputs["KeyframeUnit"]).SelectedIndex!=1||((NumericUpDown)inputs["KeyframeInterval"]).Value!=120||notices!=1||!form.HasPendingSettings||!File.ReadAllBytes(settings.ConfigPath).SequenceEqual(original))throw new Exception("Existing profile correction");form.Close();
        });
        File.WriteAllText(Path.Combine(directory,"keyframe-ui-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
}
