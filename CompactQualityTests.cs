using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class CompactQualityTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(MainForm f,string name)=>(T)typeof(MainForm).GetField(name,Flags)!.GetValue(f)!;
    static void Call(MainForm f,string name)=>typeof(MainForm).GetMethod(name,Flags)!.Invoke(f,null);
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{L.Load("ko-KR");action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}finally{L.Load("ko-KR");}File.WriteAllText(Path.Combine(directory,"compact-quality-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){EncodingMode="Automatic",StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        void Snapshot(MainForm form,string name){Application.DoEvents();using var image=new Bitmap(form.Width,form.Height);form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(directory,name+".png"));}
        Check("Narrow window default / one-time old INI migration / later custom width preserved",()=>
        {
            var s=Config("width");if(s.WindowWidth!=635)throw new Exception("New width");File.WriteAllText(s.ConfigPath,"[Recorder]\nWindowWidth=726\nQuality=87\n");s=new Settings(s.ConfigPath);
            if(s.WindowWidth!=635||s.Quality!=87)throw new Exception("Migration");s.WindowWidth=790;s.Save();if(new Settings(s.ConfigPath).WindowWidth!=790)throw new Exception("Custom width overwritten");
        });
        Check("Editable quality / 10-unit presets / slider endpoints and non-ten input / invalid input",()=>
        {
            var s=Config("input");s.EncodingMode="Direct";using var form=new MainForm(s,preview:true);form.Show();var inputs=Field<Dictionary<string,Control>>(form,"inputs");var picker=(QualityPicker)inputs["Quality"];var slider=Field<TrackBar>(form,"qpSlider");
            if(picker.DropDownStyle!=ComboBoxStyle.DropDown||!picker.Items.Cast<int>().SequenceEqual(Enumerable.Range(0,11).Select(x=>x*10)))throw new Exception("Preset list");
            foreach(int value in new[]{0,1,33,87,99,100}){picker.Text=value.ToString();if(slider.Value!=51-QualityOptions.Qp(value))throw new Exception("Input sync "+value);}
            slider.Value=0;if(picker.Value!=0||!Field<Label>(form,"qpValue").Text.Contains("51"))throw new Exception("Left endpoint");slider.Value=50;if(picker.Value!=100||Field<Label>(form,"qpValue").Text!="QP 1~9")throw new Exception("Right endpoint");
            QpTestChoices.Select((ComboBox)inputs["QpMode"],"Fixed");if(Field<Label>(form,"qpValue").Text!="QP 1")throw new Exception("Fixed display");slider.Value=25;if(picker.Value!=50||Field<Label>(form,"qpValue").Text!="QP 26")throw new Exception("Middle");
            foreach(string invalid in new[]{"","abc","101","-1"}){picker.Text=invalid;if(slider.Enabled||picker.TryValue(out _))throw new Exception("Invalid allowed "+invalid);try{_ = picker.Value;throw new Exception("No invalid exception");}catch(InvalidOperationException){}}
            picker.Value=87;Call(form,"ReadSettings");if(new Settings(s.ConfigPath).Quality!=87)throw new Exception("Non-ten persistence");
            Field<ComboBox>(form,"languageSelector").SelectedIndex=1;Field<ComboBox>(form,"languageSelector").SelectedIndex=0;if(picker.Value!=87)throw new Exception("Language changed number");form.Close();
        });
        Check("Slider scope / AV1 and MPEG4 disabled / audio disabled",()=>
        {
            using var form=new MainForm(Config("scope"),preview:true);form.Show();var inputs=Field<Dictionary<string,Control>>(form,"inputs");var slider=Field<TrackBar>(form,"qpSlider");
            if(slider.Enabled)throw new Exception("Automatic copy");((NumericUpDown)inputs["KeyframeInterval"]).Value=1;if(!slider.Enabled)throw new Exception("Post-encode");
            ((RadioButton)inputs["DirectMode"]).Checked=true;((ComboBox)inputs["Codec"]).SelectedItem="HEVC";if(!slider.Enabled)throw new Exception("HEVC");
            foreach(var codec in new[]{"AV1","MPEG4"}){((ComboBox)inputs["Codec"]).SelectedItem=codec;if(slider.Enabled)throw new Exception("Unsupported slider "+codec);}
            ((ComboBox)inputs["Codec"]).SelectedItem="H264";form.SelectAudioOnly();if(slider.Enabled)throw new Exception("Audio");form.Close();
        });
        Check("Wheel scrolls settings without changing quality or slider",()=>
        {
            var s=Config("wheel");s.EncodingMode="Direct";using var form=new MainForm(s,preview:true);form.Show();var inputs=Field<Dictionary<string,Control>>(form,"inputs");var picker=(QualityPicker)inputs["Quality"];var slider=Field<TrackBar>(form,"qpSlider");picker.Value=87;var oldSlider=slider.Value;
            var filter=Field<FormWheelFilter>(form,"wheelFilter");var panel=Field<FlowLayoutPanel>(form,"panel");
            foreach(var control in new Control[]{picker,slider}){panel.AutoScrollPosition=Point.Empty;var message=Message.Create(control.Handle,0x20A,(IntPtr)(-120<<16),IntPtr.Zero);if(!filter.PreFilterMessage(ref message)||panel.AutoScrollPosition.Y>=0||picker.Value!=87||slider.Value!=oldSlider)throw new Exception("Wheel changed setting");}form.Close();
        });
        Check("Moved hardware help dialogs retain current form owner",()=>
        {
            using var form=new MainForm(Config("help-owner"),preview:true);form.Show();var inputs=Field<Dictionary<string,Control>>(form,"inputs");
            foreach(var key in new[]{"Hardware"})
            {
                bool seen=false;string? error=null;using var timer=new System.Windows.Forms.Timer{Interval=50};timer.Tick+=(s,e)=>{var dialog=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f!=form);if(dialog is null)return;timer.Stop();seen=true;if(dialog.Owner!=form||dialog.Controls.OfType<TextBoxBase>().Single().Lines.Length<10)error="Help owner/content "+key;dialog.Close();};
                Field<FlowLayoutPanel>(form,"panel").ScrollControlIntoView(inputs[key].Parent!);timer.Start();inputs[key].Parent!.Controls.OfType<Button>().Single(b=>Equals(b.Tag,"hardware_encoding")).PerformClick();if(!seen||error is not null)throw new Exception(error??"No help");
            }
            form.Close();
        });
        foreach(var code in new[]{"ko-KR","en-US"})Check("Other settings startup JPG selection cleared; PNG/JPG editing preserved "+code,()=>
        {
            L.Load(code);
            foreach(var format in new[]{"PNG","JPG"})
            {
                var settings=Config("startup-"+code+"-"+format);settings.Language=code;settings.ScreenshotFormat=format;
                using var dialog=new EncoderSettingsForm(settings);dialog.Show();Application.DoEvents();
                if(dialog.ScreenshotQuality.SelectionLength!=0||dialog.ScreenshotQuality.ContainsFocus)throw new Exception("Initial quality selection "+format);
                using(var bitmap=new Bitmap(dialog.Width,dialog.Height)){dialog.DrawToBitmap(bitmap,new Rectangle(Point.Empty,dialog.Size));bitmap.Save(Path.Combine(directory,code+"-"+format+"-startup.png"));}
                if(format=="JPG")
                {
                    dialog.Tabs.SelectedIndex=1;Application.DoEvents();dialog.ScreenshotQuality.Focus();dialog.ScreenshotQuality.Select(0,1);
                    if(!dialog.ScreenshotQuality.Focused||dialog.ScreenshotQuality.SelectionLength!=1)throw new Exception("Manual quality selection disabled");
                }
                dialog.Close();
            }
        });
        foreach(var code in new[]{"ko-KR","en-US"})Check("Narrow layout / moved hardware option / toolbar / scroll / compact "+code,()=>
        {
            var s=Config("layout-"+code);s.Language=code;s.EncodingMode="Direct";using var form=new MainForm(s,preview:true);form.ShowInTaskbar=false;form.Show();Application.DoEvents();
            var inputs=Field<Dictionary<string,Control>>(form,"inputs");var panel=Field<FlowLayoutPanel>(form,"panel");var hardware=inputs["Hardware"];
            if(panel.Controls.GetChildIndex(hardware.Parent!)!=panel.Controls.GetChildIndex(inputs["CaptureApi"].Parent!)-1)throw new Exception("Hardware row not above capture");
            foreach(var key in new[]{"Hardware"}){var control=inputs[key];var group=control.Parent!;if(!group.ClientRectangle.Contains(control.Bounds))throw new Exception("Clipped option "+key);foreach(Control child in group.Controls)if(child.Right>group.ClientSize.Width)throw new Exception("Help clipped "+key);}
            if(panel.HorizontalScroll.Visible||panel.DisplayRectangle.Width>panel.ClientSize.Width)throw new Exception("Horizontal scroll");
            foreach(var key in new[]{"CaptureTarget","DirectEncoder","OutputFolder","Quality","QpSlider"}){var control=inputs[key];if(control.RectangleToScreen(control.ClientRectangle).Right>panel.RectangleToScreen(panel.ClientRectangle).Right)throw new Exception("Control beyond right edge "+key);}
            var folder=Field<Button>(form,"infoButton");var right=form.RectangleToClient(folder.RectangleToScreen(folder.ClientRectangle)).Right;if(right>form.ClientSize.Width||form.ClientSize.Width-right>65)throw new Exception("Toolbar right gap "+(form.ClientSize.Width-right));
            Snapshot(form,code+"-main");panel.ScrollControlIntoView(hardware.Parent!);Snapshot(form,code+"-options");panel.ScrollControlIntoView(inputs["CaptureCopyKey"].Parent!);Snapshot(form,code+"-bottom");if(!panel.ClientRectangle.Contains(inputs["CaptureCopyKey"].Parent!.Bounds))throw new Exception("Last settings partly clipped");
            foreach(int height in new[]{840,420})
            {
                form.Height=height;panel.AutoScrollPosition=new Point(0,int.MaxValue);Application.DoEvents();
                var last=inputs["CaptureCopyKey"].Parent!;
                if(!panel.ClientRectangle.Contains(last.Bounds)||panel.ClientSize.Height-last.Bottom<16)throw new Exception("Bottom row/spacing at height "+height+": "+last.Bounds+" / "+panel.ClientSize);
                Snapshot(form,code+"-bottom-"+height);
            }
            form.Height=840;
            Call(form,"ToggleCompact");foreach(var name in new[]{"advancedSettings","targetButton","record","pause","compactButton"}){var button=Field<Button>(form,name);if(!button.Visible||!form.ClientRectangle.Contains(form.RectangleToClient(button.RectangleToScreen(button.ClientRectangle))))throw new Exception("Compact button hidden "+name);}Snapshot(form,code+"-compact");Call(form,"ToggleCompact");if(form.Width!=s.WindowWidth)throw new Exception("Expanded width");form.Close();
        });
    }
}
