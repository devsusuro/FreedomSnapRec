using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class SettingsOptionsTests
{
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,uint message,IntPtr w,IntPtr l);
    static IEnumerable<Control> All(Control c)=>new[]{c}.Concat(c.Controls.Cast<Control>().SelectMany(All));
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,F)!.GetValue(o)!;
    static void Pump(Task task){var until=DateTime.UtcNow.AddSeconds(40);while(!task.IsCompleted&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}if(!task.IsCompleted)throw new TimeoutException();task.GetAwaiter().GetResult();}
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");ToolPaths.Configure(new Settings(Path.Combine(root,"tools.ini")));var results=new List<object>();
        void Check(string name,Action run){try{run();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"settings-options-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Check("New defaults, legacy explicit values and suffix persistence",()=>
        {
            var s=new Settings(Path.Combine(root,"defaults.ini"));if(s.MouseEffects.HighlightSize!=100||Enumerable.Range(0,3).Any(i=>s.MouseEffects.Click(i).DurationMs!=330)||s.WebcamSuffix!="_wcam")throw new Exception("Defaults");
            s.MouseEffects=s.MouseEffects with{HighlightSize=60,Left=new(DurationMs:370)};s.WebcamSuffix="_custom";s.Save();var loaded=new Settings(s.ConfigPath);if(loaded.MouseEffects.HighlightSize!=60||loaded.MouseEffects.Click(0).DurationMs!=370||loaded.WebcamSuffix!="_custom")throw new Exception("Existing values overwritten");loaded.WebcamSuffix="";loaded.Save();if(new Settings(s.ConfigPath).WebcamSuffix!="")throw new Exception("Empty suffix lost");
            loaded.WebcamSuffix=" cam ";loaded.RecordingPrefix="녹화 ";loaded.ScreenshotPrefix="shot";loaded.Save();var spaced=new Settings(s.ConfigPath);if(spaced.WebcamSuffix!=" cam "||spaced.RecordingPrefix!="녹화 "||spaced.ScreenshotPrefix!="shot"||!File.ReadAllLines(s.ConfigPath).Contains("ScreenshotPrefix=shot"))throw new Exception("Spaces in names lost");
        });
        Check("All main/settings/popup/click sliders: Up increases, Down decreases, horizontal keys unchanged",()=>
        {
            var s=new Settings(Path.Combine(root,"sliders.ini"));using var main=new MainForm(s,preview:true);using var settings=new EncoderSettingsForm(s);using var click=new MouseClickSettingsForm("왼쪽 클릭",new(true));main.Show();settings.Show();click.Show();Application.DoEvents();
            var sliders=All(main).Concat(All(settings)).Concat(All(click)).OfType<System.Windows.Forms.TrackBar>().ToList();sliders.AddRange(Field<List<(TrackBar Main,TrackBar Popup)>>(main,"audioGainSliders").Select(p=>p.Popup));
            if(!sliders.Contains(Field<TrackBar>(main,"qpSlider")))sliders.Add(Field<TrackBar>(main,"qpSlider"));
            if(sliders.Count<17||sliders.Any(v=>v is not AppTrackBar))throw new Exception("Missing slider coverage");
            // Exercise native key dispatch in an enabled host for every UI slider range.
            // Some original editors deliberately disable themselves (e.g. JPG quality in PNG mode).
            using var keyHost=new Form{Size=new(350,120),ShowInTaskbar=false};using var probe=new TrackBar{Dock=DockStyle.Fill};keyHost.Controls.Add(probe);keyHost.Show();probe.Focus();
            foreach(var original in sliders)
            {
                var slider=probe;slider.Minimum=0;slider.Maximum=Math.Max(1,original.Maximum);slider.Minimum=original.Minimum;slider.SmallChange=original.SmallChange;slider.LargeChange=original.LargeChange;
                int initial=(slider.Minimum+slider.Maximum)/2;slider.Value=initial;
                void Key(Keys k){SendMessage(slider.Handle,0x100,(IntPtr)(int)k,IntPtr.Zero);SendMessage(slider.Handle,0x101,(IntPtr)(int)k,IntPtr.Zero);}
                Key(Keys.Up);if(slider.Value!=initial+slider.SmallChange)throw new Exception("Up "+slider.Name);Key(Keys.Down);if(slider.Value!=initial)throw new Exception("Down "+slider.Name);
                Key(Keys.Right);if(slider.Value!=initial+slider.SmallChange)throw new Exception($"Right {slider.Name} / {slider.AccessibleName} value={slider.Value}, expected={initial+slider.SmallChange}, enabled={slider.Enabled}, visible={slider.Visible}");Key(Keys.Left);if(slider.Value!=initial)throw new Exception("Left "+slider.Name);
                slider.Value=slider.Maximum;Key(Keys.Up);if(slider.Value!=slider.Maximum)throw new Exception("Upper bound");slider.Value=slider.Minimum;Key(Keys.Down);if(slider.Value!=slider.Minimum)throw new Exception("Lower bound");
            }
            keyHost.Close();click.Close();settings.Close();main.Close();File.WriteAllText(Path.Combine(root,"slider-coverage.json"),JsonSerializer.Serialize(new{sliders=sliders.Count}));
        });
        Check("Click button choices, independent default reset and centered three-line preview",()=>
        {
            var defaults=new MouseEffectOptions().Click(2);using var form=new MouseClickSettingsForm("가운데 클릭",new(true,110,12,0,5,10,20,1200,"Disc","Shrink"),defaults);form.Show();Application.DoEvents();
            if(All(form).OfType<ComboBox>().Any()||All(form).OfType<RadioButton>().Count()!=5)throw new Exception("Choice controls");
            All(form).OfType<RadioButton>().Single(b=>b.Tag?.ToString()=="Grow").Checked=true;if(form.Value.Animation!="Grow")throw new Exception("Animation choice");
            All(form).OfType<Button>().Single(b=>b.Name=="resetClickSettings").PerformClick();if(form.Value!=defaults with{Enabled=true}||form.Value.DurationMs!=330)throw new Exception("Per-button reset");
            using var bmp=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bmp,new(Point.Empty,form.Size));bmp.Save(Path.Combine(root,"click-settings.png"));form.Close();
            using var editor=new MouseEffectEditor();editor.LoadOptions(new(HighlightSize:70));var slider=Field<TrackBar>(editor,"size");slider.Parent!.Controls.OfType<Button>().Single().PerformClick();if(editor.ReadOptions().HighlightSize!=100)throw new Exception("Highlight reset");
        });
        Check("Webcam filename heading, validation, preview and settings round-trip",()=>
        {
            var s=new Settings(Path.Combine(root,"names.ini"));using var form=new EncoderSettingsForm(s);form.Show();form.Tabs.SelectedIndex=4;Application.DoEvents();
            var heading=All(form).OfType<Label>().Single(l=>l.Name=="webcamNameHeading");if(!heading.Font.Bold||form.WebcamSuffix.Text!="_wcam"||!form.WebcamNamePreview.Text.EndsWith("_wcam.mp4"))throw new Exception("Heading/preview");
            form.WebcamSuffix.Text="*bad";if(form.Save.Enabled)throw new Exception("Invalid suffix accepted");form.WebcamSuffix.Text="_camera";if(!form.Save.Enabled)throw new Exception("Valid suffix disabled");
            using(var bmp=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bmp,new(Point.Empty,form.Size));bmp.Save(Path.Combine(root,"filename-settings.png"));}form.SaveValues();if(new Settings(s.ConfigPath).WebcamSuffix!="_camera")throw new Exception("Save suffix");
        });
        foreach(bool only in new[]{false,true})foreach(string suffix in new[]{"_wcam","_custom",""})Check((only?"Webcam only":"Separate webcam")+" output, suffix="+suffix+", collision preserves existing file",()=>Pump(Record(root,only,suffix)));
    }
    static async Task Record(string root,bool only,string suffix)
    {
        string dir=Path.Combine(root,(only?"only":"separate")+(suffix.Length==0?"-empty":suffix));Directory.CreateDirectory(dir);string original=Path.Combine(dir,"clip.mp4");File.WriteAllText(original,"keep");
        var s=new Settings(Path.Combine(dir,"test.ini")){OutputFolder=dir,WebcamSuffix=suffix,Webcam=true,WebcamSaveMode="Separate",CaptureTarget=only?"Webcam":"Rectangle",Mode="화면만",SystemAudio=false,Microphone=false,RecordingPrefix="clip",RecordingDateFormat="None",SequenceOnCollisionOnly=true};
        string file;
        if(only)
        {
            using var session=new WebcamOnlySession(s,_=>new Camera(),(a,p)=>new AudioCaptureSession(a,p,Array.Empty<WaveFormat>()));var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();await Task.Delay(250);session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(20));if(!result.Item1)throw new Exception(result.Item2);file=Directory.GetFiles(dir,"*.mp4").Single(p=>p!=original);
        }
        else
        {
            using var recording=WebcamRecording.Prepare(s,Path.Combine(dir,"clip"),_=>new Camera())!;var clock=Stopwatch.StartNew();recording.Begin(()=>clock.Elapsed);await Task.Delay(250);clock.Stop();var result=await recording.StopAsync();file=result.Path??throw new Exception(result.Error);
        }
        string expected=suffix.Length==0?"clip_001.mp4":"clip"+suffix+".mp4";if(Path.GetFileName(file)!=expected||File.ReadAllText(original)!="keep")throw new Exception("Name/overwrite: "+file);
        var decoded=await RecordingSession.RunFfmpeg(["-v","error","-i",file,"-f","null","-"],15);if(decoded.Code!=0)throw new Exception(decoded.Log);
    }
    sealed class Camera:IWebcamFrames
    {
        public int Width=>64;public int Height=>48;public int Fps=>30;
        public async Task Read(byte[] pixels,CancellationToken cancel){await Task.Delay(30,cancel);for(int i=0;i<pixels.Length;i+=4){pixels[i]=70;pixels[i+1]=100;pixels[i+2]=120;pixels[i+3]=255;}}
        public void Dispose(){}
    }
}
