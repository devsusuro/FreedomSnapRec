using System.Reflection;
using System.Text.Json;
using System.Diagnostics;
namespace FreedomSnapRec;
internal static class QualityTests
{
    const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
    internal static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Save()=>File.WriteAllText(Path.Combine(directory,"quality-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        void Check(string name,Action test){try{test();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}Save();}
        async Task Encode(string name,Settings settings,List<string> options)
        {
            try
            {
                var file=Path.Combine(directory,name+".mp4");var args=new List<string>{"-hide_banner","-y","-f","lavfi","-i","testsrc2=size=160x128:rate=8:duration=1","-an"};args.AddRange(options);args.Add(file);
                var encoded=await RecordingSession.RunFfmpeg(args);if(encoded.Code!=0)throw new Exception(encoded.Log);
                var decoded=await RecordingSession.RunFfmpeg(new List<string>{"-v","error","-i",file,"-f","null","-"});if(decoded.Code!=0||decoded.Log.Trim().Length>0)throw new Exception(decoded.Log);
                var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"tools/ffprobe.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
                foreach(var arg in new[]{"-v","error","-count_frames","-select_streams","v:0","-show_entries","stream=nb_read_frames,profile,level,width,height","-of","json",file})info.ArgumentList.Add(arg);
                using var probe=Process.Start(info)!;var text=await probe.StandardOutput.ReadToEndAsync();await probe.WaitForExitAsync();using var json=JsonDocument.Parse(text);var stream=json.RootElement.GetProperty("streams")[0];
                if(stream.GetProperty("nb_read_frames").GetString()!="8"||stream.GetProperty("width").GetInt32()!=160||stream.GetProperty("height").GetInt32()!=128)throw new Exception("Frames/geometry "+text);
                results.Add(new{name,passed=true});
            }
            catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}Save();
        }
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){EncodingMode="Automatic",Area=new Rectangle(0,0,160,128),Fps=8,Mode="화면만",FixedFps=true,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        Check("Quality mapping endpoints / monotonic / OpenH264 limits / Windows quality clamp",()=>
        {
            if(QualityOptions.Qp(100)!=1||QualityOptions.Qp(50)!=26||QualityOptions.Qp(0)!=51)throw new Exception("Mapping");
            for(int q=0;q<=100;q++)if(QualityOptions.Qp(q) is <1 or >51||(q>0&&QualityOptions.Qp(q)>QualityOptions.Qp(q-1)))throw new Exception("Monotonic");
            if(QualityOptions.WindowsQuality(0)!=1||QualityOptions.WindowsQuality(100)!=100)throw new Exception("Windows clamp");
            var s=Config("default");if(s.QpMode!="Range")throw new Exception("Default");s.Quality=0;s.QpMode="Fixed";s.Save();var read=new Settings(s.ConfigPath);if(read.Quality!=0||read.QpMode!="Fixed")throw new Exception("INI persistence");
            File.WriteAllText(s.ConfigPath,"[Recorder]\nQpMode=unknown\n");if(new Settings(s.ConfigPath).QpMode!="Range")throw new Exception("Invalid INI fallback");
        });
        Check("CPU H264 CLI range/fixed / other encoder modes unchanged",()=>
        {
            string Value(List<string> args,string key)=>args[args.IndexOf(key)+1];
            var s=Config("args");s.EncodingMode="Direct";
            foreach(var quality in new[]{0,50,100})foreach(var mode in new[]{"Range","Fixed"})
            {
                s.Quality=quality;s.QpMode=mode;s.KeyframeInterval=1;
                foreach(var args in new[]{DirectEncoderOptions.Build(s),VideoEncodingOptions.Build(s)})
                    if(Value(args,"-qmin")!=QualityOptions.Qp(quality).ToString()||Value(args,"-qmax")!=QualityOptions.OpenH264Max(s).ToString())throw new Exception("H264 options");
            }
            foreach(var vendor in new[]{"CPU","AMD","NVIDIA","Intel"})foreach(var codec in new[]{"H264","HEVC","AV1","MPEG4"})
            {
                if(codec=="MPEG4"&&vendor!="CPU"||codec=="H264"&&vendor=="CPU")continue;
                s.Codec=codec;s.DirectEncoder=vendor;s.QpMode="Range";var a=DirectEncoderOptions.Build(s);s.QpMode="Fixed";if(!a.SequenceEqual(DirectEncoderOptions.Build(s)))throw new Exception("Unexpected QP mode effect "+vendor+codec);
            }
        });
        Check("UI scope / languages / zero input / persisted selection / QP help dialog",()=>
        {
            var s=Config("ui");using var form=new MainForm(s,preview:true);form.ShowInTaskbar=false;form.Show();Application.DoEvents();
            var inputs=(Dictionary<string,Control>)typeof(MainForm).GetField("inputs",Flags)!.GetValue(form)!;var mode=(ComboBox)inputs["QpMode"];var interval=(NumericUpDown)inputs["KeyframeInterval"];
            if(mode.Enabled)throw new Exception("Automatic copy path enabled");interval.Value=1;if(!mode.Enabled)throw new Exception("Automatic post-conversion disabled");interval.Value=0;
            ((RadioButton)inputs["DirectMode"]).Checked=true;if(!mode.Enabled)throw new Exception("CPU H264 disabled");((ComboBox)inputs["DirectEncoder"]).SelectedIndex=1;if(mode.Enabled)throw new Exception("GPU enabled");((ComboBox)inputs["DirectEncoder"]).SelectedIndex=0;
            QpTestChoices.Select(mode,"Fixed");((QualityPicker)inputs["Quality"]).Value=0;
            var language=(ComboBox)typeof(MainForm).GetField("languageSelector",Flags)!.GetValue(form)!;
            for(int i=0;i<3;i++){language.SelectedIndex=i;if(QpTestChoices.Selected(mode)!="Fixed"||((QualityPicker)inputs["Quality"]).Value!=0||!mode.Enabled)throw new Exception("Language reset");}
            language.SelectedIndex=0;typeof(MainForm).GetMethod("ReadSettings",Flags)!.Invoke(form,null);var loaded=new Settings(s.ConfigPath);if(loaded.QpMode!="Fixed"||loaded.Quality!=0)throw new Exception("UI INI");
            bool inspected=false;string? error=null;using var timer=new System.Windows.Forms.Timer{Interval=50};timer.Tick+=(sender,e)=>{var dialog=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f!=form);if(dialog is null)return;timer.Stop();inspected=true;var text=dialog.Controls.OfType<TextBoxBase>().Single().Text;if(!text.Contains("최솟값과 최댓값")||text.Contains("랜덤")||text.Split('\n').Length<15)error="Help text";dialog.Close();};
            timer.Start();mode.Parent!.Controls.OfType<Button>().Single().PerformClick();if(!inspected||error is not null)throw new Exception(error??"Missing help");
            using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(directory,"qp-mode-ui.png"));}
            form.SelectAudioOnly();if(mode.Enabled)throw new Exception("Audio scope");typeof(MainForm).GetMethod("UseCustomArea",Flags)!.Invoke(form,null);((ComboBox)inputs["Codec"]).SelectedItem="HEVC";if(mode.Enabled||QpTestChoices.Selected(mode)!="Fixed")throw new Exception("Non-H264 scope/persistence");form.Close();
        });
        SynchronizationContext.SetSynchronizationContext(null);
        foreach(int quality in new[]{0,100})foreach(string mode in new[]{"Range","Fixed"})
        {var s=Config("encode");s.Quality=quality;s.QpMode=mode;await Encode($"CPU-H264-{quality}-{mode}",s,DirectEncoderOptions.Build(s));}
        foreach(int quality in new[]{0,100})foreach(string vendor in new[]{"CPU","AMD"})foreach(string codec in vendor=="CPU"?new[]{"HEVC"}:new[]{"H264","HEVC"})
        {var s=Config("encoder");s.Quality=quality;s.DirectEncoder=vendor;s.Codec=codec;if(vendor=="AMD")s.Area=new Rectangle(0,0,320,240);await Encode($"{vendor}-{codec}-{quality}",s,DirectEncoderOptions.Build(s));}
    }
}
