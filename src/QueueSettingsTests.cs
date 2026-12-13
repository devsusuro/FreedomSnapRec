using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class QueueSettingsTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll",SetLastError=true)]
    static extern bool GetWindowDisplayAffinity(IntPtr window,out uint affinity);
    static readonly BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
    internal static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Save()=>File.WriteAllText(Path.Combine(directory,"queue-settings-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}Save();}
        async Task CheckAsync(string name,Func<Task> action){try{await action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}Save();}
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        Check("44100 default / saved 48000 preserved / one-time frame conversion / fractional INI",()=>
        {
            var s=Config("defaults");if(s.SampleRate!=44100||s.EncoderQueueFrames!=0||s.EncoderQueueMemoryMB!=128)throw new Exception("Defaults");
            var path=Path.Combine(directory,"legacy.ini");File.WriteAllText(path,"[Recorder]\nFps=90\nKeyframeInterval=60\nKeyframeUnit=Frames\nSampleRate=48000\n");s=new Settings(path);
            if(s.KeyframeUnit!="Seconds"||s.KeyframeInterval!=.667m||s.SampleRate!=48000)throw new Exception("Legacy conversion");s.Save();
            if(new Settings(path).KeyframeInterval!=.667m)throw new Exception("Repeated conversion");
            s.KeyframeUnit="Frames";s.KeyframeInterval=60;s.EncoderQueueFrames=16;s.EncoderQueueMemoryMB=256;s.Save();var reload=new Settings(path);
            if(reload.KeyframeUnit!="Frames"||reload.KeyframeInterval!=60||reload.EncoderQueueFrames!=16||reload.EncoderQueueMemoryMB!=256)throw new Exception("Explicit choices not preserved");
            var culture=CultureInfo.CurrentCulture;
            try{CultureInfo.CurrentCulture=new CultureInfo("fr-FR");s.KeyframeUnit="Seconds";s.KeyframeInterval=.5m;s.Save();var args=new List<string>();s.FixedFps=true;KeyframeOptions.Add(args,s);if(!args.Last().EndsWith("*0.5)"))throw new Exception("Culture-dependent CFR expression");s.FixedFps=false;s.Container="mp4";KeyframeOptions.Add(args,s);if(!args.Last().EndsWith("prev_forced_t+0.5))"))throw new Exception("Culture-dependent VFR expression");if(new Settings(path).KeyframeInterval!=.5m)throw new Exception("Decimal INI");}
            finally{CultureInfo.CurrentCulture=culture;}
        });
        Check("Automatic 640x480/FHD/UHD/8K memory budget / manual override / too-small error",()=>
        {
            var s=Config("capacity");
            foreach(var (size,expected) in new[]{(new Size(640,480),109),(new Size(1920,1080),16),(new Size(3840,2160),4),(new Size(7680,4320),1)})
            {
                var p=EncoderQueuePlan.Resolve(s,size);if(p.Frames!=expected||p.Bytes>128*EncoderQueuePlan.MB)throw new Exception("Auto capacity for "+size);
            }
            s.EncoderQueueFrames=16;s.EncoderQueueMemoryMB=16;var manual=EncoderQueuePlan.Resolve(s,new Size(3840,2160));if(manual.Frames!=16||manual.Bytes<500*EncoderQueuePlan.MB)throw new Exception("Manual unexpectedly limited");
            s.EncoderQueueFrames=0;try{EncoderQueuePlan.Resolve(s,new Size(3840,2160));throw new Exception("Insufficient budget ignored");}catch(InvalidOperationException){}
        });
        Check("Real bounded queue absorbs burst / preserves order/timestamps / rejects overflow",()=>
        {
            foreach(int capacity in new[]{2,8,16,32,48,64,109})
            {
                var channel=new EncoderQueuePlan(capacity,capacity*4).CreateChannel();
                for(int i=0;i<capacity;i++)if(!channel.Writer.TryWrite((new byte[]{(byte)i},TimeSpan.FromMilliseconds(i*10))))throw new Exception("Early overflow");
                if(channel.Writer.TryWrite((new byte[]{99},TimeSpan.Zero)))throw new Exception("Unbounded queue");
                for(int i=0;i<capacity;i++){if(!channel.Reader.TryRead(out var frame)||frame.Pixels[0]!=i||frame.Time!=TimeSpan.FromMilliseconds(i*10))throw new Exception("Order/time changed");}
                if(!channel.Writer.TryWrite((new byte[]{42},TimeSpan.Zero)))throw new Exception("No recovery after drain");channel.Writer.TryComplete();
            }
        });
        Check("Separate bilingual settings / memory enabled only Auto / cancel/save/too-small behavior",()=>
        {
            foreach(var language in new[]{"ko-KR","en-US"})
            {
                L.Load(language);var s=Config("dialog-"+language);s.Language=language;
                using(var form=new EncoderSettingsForm(s))
                {
                    form.ShowInTaskbar=false;form.Opacity=0;form.Show();Application.DoEvents();
                    using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(directory,"queue-dialog-"+language+".png"));}
                    if(!form.MemoryMB.Enabled||!form.Estimate.Text.Contains(EncoderQueuePlan.Resolve(s,s.Area.Size).Frames.ToString()))throw new Exception("Default UI");
                    form.QueueMode.SelectedIndex=4;if(form.MemoryMB.Enabled)throw new Exception("Manual memory enabled");form.MemoryMB.Value=256;form.Close();
                }
                if(s.EncoderQueueFrames!=0||s.EncoderQueueMemoryMB!=128||File.Exists(s.ConfigPath))throw new Exception("Cancel modified settings");
                using(var form=new EncoderSettingsForm(s)){form.QueueMode.SelectedIndex=3;form.MemoryMB.Value=256;form.SaveValues();}
                var saved=new Settings(s.ConfigPath);if(saved.EncoderQueueFrames!=8||saved.EncoderQueueMemoryMB!=256)throw new Exception("Save not persisted");
                s.Area=new Rectangle(0,0,3840,2160);s.EncoderQueueFrames=0;s.EncoderQueueMemoryMB=16;
                using(var form=new EncoderSettingsForm(s)){if(form.Save.Enabled)throw new Exception("Impossible budget accepted");form.QueueMode.SelectedIndex=1;if(!form.Save.Enabled||form.MemoryMB.Enabled)throw new Exception("Manual override not available");}
            }
            L.Load("ko-KR");
        });
        Check("Top-left Settings opens dialog / recording lock / fractional unit survives language switch / tooltip",()=>
        {
            var s=Config("main");s.KeyframeInterval=.667m;
            using var main=new MainForm(s,preview:true);main.ShowInTaskbar=false;main.Opacity=0;main.Show();Application.DoEvents();
            var button=(Button)typeof(MainForm).GetField("advancedSettings",Flags)!.GetValue(main)!;
            var language=(ComboBox)typeof(MainForm).GetField("languageSelector",Flags)!.GetValue(main)!;
            var inputs=(Dictionary<string,Control>)typeof(MainForm).GetField("inputs",Flags)!.GetValue(main)!;
            if(button.Text!=""||button.Image is null||button.Left>=language.Left)throw new Exception("Settings placement");
            using(var bitmap=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(bitmap,new Rectangle(Point.Empty,main.Size));bitmap.Save(Path.Combine(directory,"main-settings.png"));}
            bool opened=false;using(var timer=new System.Windows.Forms.Timer{Interval=50})
            {
                timer.Tick+=(sender,e)=>{var dialog=Application.OpenForms.OfType<EncoderSettingsForm>().SingleOrDefault();if(dialog is null)return;opened=true;timer.Stop();typeof(MainForm).GetMethod("ToggleRecording",Flags)!.Invoke(main,null);if(typeof(MainForm).GetField("session",Flags)!.GetValue(main) is not null)throw new Exception("Recording started while settings dialog open");dialog.Close();};timer.Start();button.PerformClick();
            }
            if(!opened)throw new Exception("Settings dialog did not open");
            language.SelectedIndex=1;language.SelectedIndex=0;
            if(((NumericUpDown)inputs["KeyframeInterval"]).Value!=.667m||((ComboBox)inputs["KeyframeUnit"]).SelectedIndex!=0)throw new Exception("Language switch rounded fractional seconds");
            var help=(HelpService)typeof(MainForm).GetField("help",Flags)!.GetValue(main)!;
            var tooltip=(ToolTip)typeof(HelpService).GetField("tips",Flags)!.GetValue(help)!;
            var helpButton=inputs["Hardware"].Parent!.Controls.OfType<Button>().Single(b=>Equals(b.Tag,"hardware_encoding"));
            typeof(Control).GetMethod("OnMouseEnter",Flags)!.Invoke(helpButton,new[]{EventArgs.Empty});
            if(string.IsNullOrWhiteSpace(tooltip.GetToolTip(helpButton)))throw new Exception("Missing hardware tooltip");
            using var session=new RecordingSession(s);typeof(MainForm).GetField("session",Flags)!.SetValue(main,session);typeof(RecordingSession).GetProperty("Active")!.SetValue(session,true);
            typeof(MainForm).GetMethod("UpdateRecordingVisual",Flags)!.Invoke(main,null);if(button.Enabled)throw new Exception("Recording settings unlocked");
            typeof(RecordingSession).GetProperty("Active")!.SetValue(session,false);typeof(MainForm).GetMethod("UpdateRecordingVisual",Flags)!.Invoke(main,null);main.Close();
        });
        Check("Extended manual frame counts and INI persistence / auto uses all whole frames within budget",()=>
        {
            foreach(int frames in new[]{32,48,64})
            {
                var s=Config("extended-"+frames);s.EncoderQueueFrames=frames;s.Save();if(new Settings(s.ConfigPath).EncoderQueueFrames!=frames)throw new Exception("INI "+frames);
                if(EncoderQueuePlan.Resolve(s,new Size(600,448)).Frames!=frames)throw new Exception("Manual "+frames);
            }
            var automatic=Config("auto-max");
            foreach(var size in new[]{new Size(600,448),new Size(320,240),new Size(640,480),new Size(1920,1080)})
            {
                var plan=EncoderQueuePlan.Resolve(automatic,size);long frameBytes=(long)size.Width*size.Height*4;
                if(plan.Bytes>128*EncoderQueuePlan.MB||plan.Bytes+frameBytes<=128*EncoderQueuePlan.MB)throw new Exception("Not maximum for "+size);
            }
        });
        foreach(var language in new[]{"ko-KR","en-US"})Check("Queue spacing / capture-exclusion default, live apply, cancel / codec help: "+language,()=>
        {
            L.Load(language);var s=Config("capture-exclusion-"+language);s.Language=language;if(s.ExcludeMainWindowFromCapture)throw new Exception("Default exclusion");
            using var main=new MainForm(s,preview:true);main.Show();Application.DoEvents();main.ApplyMainCaptureExclusion();
            uint Affinity(){if(!GetWindowDisplayAffinity(main.Handle,out var flag))throw new Exception("Cannot query capture exclusion");return flag;}
            if(Affinity()!=0)throw new Exception("Default flag");
            using(var dialog=new EncoderSettingsForm(s))
            {
                dialog.Show();Application.DoEvents();if(dialog.QueueMode.Items.Count!=8)throw new Exception("Queue choices");
                if(dialog.QueueMode.Parent!.Margin.Top<dialog.Font.Height)throw new Exception("Queue gap");
                if(dialog.ExcludeMainWindow.Checked)throw new Exception("Checkbox default");
                using var image=new Bitmap(dialog.Width,dialog.Height);dialog.DrawToBitmap(image,new Rectangle(Point.Empty,dialog.Size));image.Save(Path.Combine(directory,"updated-settings-"+language+".png"));
                dialog.ExcludeMainWindow.Checked=true;dialog.QueueMode.SelectedIndex=7;dialog.SaveValues();
            }
            if(!new Settings(s.ConfigPath).ExcludeMainWindowFromCapture||s.EncoderQueueFrames!=64)throw new Exception("New options not saved");
            main.ApplyMainCaptureExclusion();if(Affinity()!=0x11)throw new Exception("Exclusion enable");
            using(var dialog=new EncoderSettingsForm(s)){dialog.ExcludeMainWindow.Checked=false;dialog.Close();}if(!s.ExcludeMainWindowFromCapture||Affinity()!=0x11)throw new Exception("Cancel applied");
            using var timer=new System.Windows.Forms.Timer{Interval=50};timer.Tick+=(sender,e)=>
            {
                var dialog=Application.OpenForms.OfType<EncoderSettingsForm>().FirstOrDefault();if(dialog is null)return;timer.Stop();dialog.ExcludeMainWindow.Checked=false;dialog.SaveValues();
            };
            timer.Start();((Button)typeof(MainForm).GetField("advancedSettings",Flags)!.GetValue(main)!).PerformClick();
            if(s.ExcludeMainWindowFromCapture||Affinity()!=0)throw new Exception("Saved checkbox not applied immediately");
            var area=(AreaForm)typeof(MainForm).GetField("area",Flags)!.GetValue(main)!;area.Show();Application.DoEvents();if(!GetWindowDisplayAffinity(area.Handle,out var areaFlag)||areaFlag!=0x11)throw new Exception("Area exclusion changed");area.Hide();
            using var help=new HelpService();if(!help.Read("main_capture_exclusion","").Contains("HyperSnap")||!help.Read("video_codec","").Contains(language=="ko-KR"?"Windows 자동선택 방식":language=="en-US"?"With Windows automatic selection":"Windows自動選択方式"))throw new Exception("Updated help");
            main.Close();
        });
        L.Load("ko-KR");
        SynchronizationContext.SetSynchronizationContext(null);
        foreach(int frames in new[]{0,2,16,32,48,64})await CheckAsync("Actual direct session queue="+(frames==0?"Auto":frames)+" / stop drains frames",async()=>
        {
            var s=Config("session-"+frames);s.Mode="화면만";s.EncodingMode="Direct";s.DirectEncoder="CPU";s.Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location,new Size(320,240));s.EncoderQueueFrames=frames;s.OutputFolder=Path.Combine(directory,"session-"+frames);
            using var session=new DirectRecordingSession(s,()=>new Fixture());var done=new TaskCompletionSource<(bool Ok,string Path)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,path)=>done.TrySetResult((ok,path));
            session.Start();if(session.QueueCapacity!=EncoderQueuePlan.Resolve(s,s.Area.Size).Frames)throw new Exception("Session ignored queue setting");await Task.Delay(500);session.Stop();
            var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(30));if(!result.Ok||!File.Exists(result.Path.Split('\n')[0]))throw new Exception(result.Path);
            var decode=await RecordingSession.RunFfmpeg(new[]{"-v","error","-xerror","-i",result.Path.Split('\n')[0],"-f","null","-"},15);if(decode.Code!=0)throw new Exception(decode.Log);
        });
        await CheckAsync("Fractional second keyframes actual timestamps",async()=>
        {
            var s=Config("fractional");s.KeyframeInterval=.5m;s.Mode="화면만";s.Area=new Rectangle(0,0,320,240);
            var path=Path.Combine(directory,"half-seconds.mp4");var args=new List<string>{"-hide_banner","-y","-f","lavfi","-i","testsrc2=size=320x240:rate=10:duration=2.1"};args.AddRange(VideoEncodingOptions.Build(s));args.Add(path);var result=await RecordingSession.RunFfmpeg(args,30);if(result.Code!=0)throw new Exception(result.Log);
            var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"tools","ffprobe.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};foreach(var arg in new[]{"-v","error","-select_streams","v","-show_frames","-show_entries","frame=key_frame,best_effort_timestamp_time","-of","json",path})info.ArgumentList.Add(arg);
            using var probe=Process.Start(info)!;var output=await probe.StandardOutput.ReadToEndAsync();await probe.WaitForExitAsync();using var doc=JsonDocument.Parse(output);var times=doc.RootElement.GetProperty("frames").EnumerateArray().Where(f=>f.GetProperty("key_frame").GetInt32()==1).Select(f=>double.Parse(f.GetProperty("best_effort_timestamp_time").GetString()!,CultureInfo.InvariantCulture)).ToArray();
            if(new[]{0d,.5,1,1.5,2}.Any(t=>!times.Any(k=>Math.Abs(k-t)<.002)))throw new Exception(string.Join(',',times));
        });
    }
    sealed class Fixture : DirectRecordingSession.IFrameSource
    {
        int frame;readonly Stopwatch clock=Stopwatch.StartNew();double last=-1;
        public int Read(byte[] pixels){if(clock.Elapsed.TotalSeconds-last<1d/60)return 0;last=clock.Elapsed.TotalSeconds;frame++;for(int i=0;i<pixels.Length;i+=4){pixels[i]=(byte)(frame%200);pixels[i+1]=100;pixels[i+2]=180;pixels[i+3]=255;}return 1;}
        public void MoveTo(Point location){}public void Dispose(){}
    }
}
