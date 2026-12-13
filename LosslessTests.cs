using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class LosslessTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(MainForm f,string name)=>(T)typeof(MainForm).GetField(name,Flags)!.GetValue(f)!;
    static void Call(MainForm f,string name)=>typeof(MainForm).GetMethod(name,Flags)!.Invoke(f,null);
    static byte[] Pattern(int w,int h,int phase=0)
    {
        var data=new byte[w*h*4];for(int y=0;y<h;y++)for(int x=0;x<w;x++){int i=(y*w+x)*4;data[i]=(byte)(x*11+y*3+phase*17);data[i+1]=(byte)(x*7+y*13+phase*31);data[i+2]=(byte)(x*19+y*5+phase*47);data[i+3]=255;}return data;
    }
    static byte[] Rgb(byte[] bgra){var data=new byte[bgra.Length/4*3];for(int i=0,j=0;i<bgra.Length;i+=4){data[j++]=bgra[i];data[j++]=bgra[i+1];data[j++]=bgra[i+2];}return data;}
    internal static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Save()=>File.WriteAllText(Path.Combine(directory,"lossless-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        void Check(string name,Action test){try{L.Load("ko-KR");test();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}finally{L.Load("ko-KR");}Save();}
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",OutputFolder=directory,Mode="화면만",SystemAudio=false,EncodingMode="Direct",DirectEncoder="CPU",Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Left+20,Screen.PrimaryScreen.Bounds.Top+20,64,48),Fps=60};
        Check("Window placement: negative coordinates / removed monitor / oversized window / INI roundtrip and absent keys",()=>
        {
            var screens=new[]{new Rectangle(-1920,0,1920,1040),new Rectangle(0,0,1920,1040)};
            if(WindowPlacement.Restore(new Point(-1500,80),new Size(650,840),screens)!=new Point(-1500,80))throw new Exception("Negative position changed");
            var p=WindowPlacement.Restore(new Point(5000,5000),new Size(650,840),screens);if(p!=new Point(1270,200))throw new Exception("Offscreen "+p);
            if(WindowPlacement.Restore(new Point(100,100),new Size(3000,2000),screens)!=Point.Empty)throw new Exception("Oversized placement");
            var s=Config("position-ini");if(s.WindowLocation is not null)throw new Exception("Old INI position");s.WindowLocation=new Point(-1500,80);s.Save();if(new Settings(s.ConfigPath).WindowLocation!=s.WindowLocation)throw new Exception("Position roundtrip");
            File.WriteAllText(s.ConfigPath,"[Recorder]\nWindowX=2147483647\nWindowY=5\n");if(new Settings(s.ConfigPath).WindowLocation is not null)throw new Exception("Invalid position accepted");
        });
        Check("Actual main-window close/reopen / compact position / maximized restore coordinates",()=>
        {
            var s=Config("position-ui");var target=WindowPlacement.Restore(Screen.PrimaryScreen!.WorkingArea.Location+new Size(40,40),new Size(650,840),Screen.AllScreens.Select(x=>x.WorkingArea));
            using(var f=new MainForm(s,preview:true)){f.Show();Application.DoEvents();f.Location=target;f.Close();}
            var loaded=new Settings(s.ConfigPath);if(loaded.WindowLocation!=target)throw new Exception("Close did not save");
            using(var f=new MainForm(loaded,preview:true)){f.Show();Application.DoEvents();if(f.Location!=target)throw new Exception("Reopen location "+f.Location);Call(f,"ToggleCompact");f.Location=target+new Size(10,10);f.Close();}
            loaded=new Settings(s.ConfigPath);using(var f=new MainForm(loaded,preview:true)){f.Show();Application.DoEvents();if(f.Location!=loaded.WindowLocation||!loaded.CompactWindow)throw new Exception("Compact restore");Call(f,"ToggleCompact");f.WindowState=FormWindowState.Maximized;Application.DoEvents();var restore=f.RestoreBounds.Location;Call(f,"SaveWindowState");if(loaded.WindowLocation!=restore)throw new Exception("Maximized location");f.Close();}
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check("Lossless UI / FPS right alignment / disabled pause tooltip / Intel and help "+code,()=>
        {
            var s=Config("ui-"+code);s.Language=code;s.Quality=73;using var f=new MainForm(s,preview:true);f.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(f,"inputs");
            var fps=inputs["Fps"];var fixedFps=inputs["FixedFps"];var fpsHelp=fps.Parent!.Controls.OfType<Button>().Single();
            if(fixedFps.Parent!=fps.Parent||fixedFps.Left<fpsHelp.Right+10||Math.Abs(fixedFps.Right-fps.Parent.ClientSize.Width)>8)throw new Exception("FPS inline placement");
            var pause=Field<PauseButton>(f,"pause");var tip=(ToolTip)typeof(PauseButton).GetField("hint",Flags)!.GetValue(pause)!;
            if(pause.Enabled||!pause.Parent!.Enabled||tip.GetToolTip(pause.Parent)!=pause.HintText||pause.AccessibleDescription!=L.T("pause.hint")+"\n"+ShortcutHints.Global(s.PauseKey))throw new Exception("Disabled pause hint host");
            var enc=(ComboBox)inputs["DirectEncoder"];if(!enc.Items[3]!.ToString()!.Contains(code=="ko-KR"?"테스트되지 않음":code=="en-US"?"Untested":"未検証"))throw new Exception("Intel label");
            foreach(string codec in new[]{"FFV1","UtVideo"})
            {
                ((ComboBox)inputs["Codec"]).SelectedItem="H264";Field<RadioButton>(f,"automatic").Checked=true;enc.SelectedIndex=1;
                ((ComboBox)inputs["Container"]).SelectedItem="mp4";((ComboBox)inputs["Codec"]).SelectedItem=codec;Application.DoEvents();
                if(!Field<RadioButton>(f,"direct").Checked||Field<RadioButton>(f,"automatic").Enabled||enc.SelectedIndex!=0||enc.Enabled||((ComboBox)inputs["Container"]).Text!="mkv"||inputs["Quality"].Enabled||inputs["QpSlider"].Enabled||inputs["QpMode"].Enabled||inputs["Hardware"].Enabled)throw new Exception("Lossless controls "+codec);
                if(inputs["KeyframeInterval"].Enabled!=(codec=="FFV1"))throw new Exception("Lossless keyframes "+codec);
                ((ComboBox)inputs["Container"]).SelectedItem="mp4";if(((ComboBox)inputs["Container"]).Text!="mkv")throw new Exception("Invalid MP4 selection");
                ((ComboBox)inputs["Container"]).SelectedItem="avi";Call(f,"ReadSettings");if(s.Codec!=codec||s.Container!="avi"||s.EncodingMode!="Direct"||s.DirectEncoder!="CPU"||s.Quality!=73)throw new Exception("Lossless persistence");
                using var preview=new Bitmap(f.Width,f.Height);f.DrawToBitmap(preview,new Rectangle(Point.Empty,f.Size));preview.Save(Path.Combine(directory,code+"-"+codec+".png"));
            }
            ((ComboBox)inputs["Codec"]).SelectedItem="H264";if(!inputs["Quality"].Enabled||((QualityPicker)inputs["Quality"]).Value!=73||!Field<RadioButton>(f,"automatic").Enabled)throw new Exception("Lossy controls not restored");
            string root=L.DirectoryPath;var capture=File.ReadAllLines(Path.Combine(root,"capture_method.md"));if(capture.Length<2||!capture[1].Contains("WindowsGraphicsCapture"))throw new Exception("Capture test note");
            string direct=File.ReadAllText(Path.Combine(root,"direct_encoding.md"));if(!direct.Contains(code=="ko-KR"?"녹화 종료시 뜨는":code=="en-US"?"when recording ends":"録画終了時"))throw new Exception("Dropped-frame explanation");
            using var image=new Bitmap(f.Width,f.Height);f.DrawToBitmap(image,new Rectangle(Point.Empty,f.Size));image.Save(Path.Combine(directory,code+"-layout.png"));f.Close();
        });
        Check("Lossless invalid encoder/container rejected before capture / RGB options exclude YUV and quality",()=>
        {
            var s=Config("invalid");s.Codec="FFV1";s.Container="mkv";
            foreach(var pair in new[]{("Automatic","CPU","mkv"),("Direct","AMD","mkv"),("Direct","CPU","mp4")})
            {s.EncodingMode=pair.Item1;s.DirectEncoder=pair.Item2;s.Container=pair.Item3;try{LosslessOptions.Validate(s);throw new Exception("Invalid lossless accepted");}catch(InvalidOperationException e) when(e.Message==L.T("lossless.required")){} }
            s.EncodingMode="Direct";s.DirectEncoder="CPU";s.Container="mkv";
            foreach(var codec in new[]{"FFV1","UtVideo"}){s.Codec=codec;var args=DirectEncoderOptions.Build(s);if(args.Contains("-vf")||args.Contains("yuv420p")||args.Contains("-qmin")||args.Contains("-qp")||args.Contains("-b:v"))throw new Exception("Lossy conversion in "+codec);}
        });
        SynchronizationContext.SetSynchronizationContext(null);
        foreach(string codec in new[]{"FFV1","UtVideo"})foreach(string container in new[]{"mkv","avi"})foreach(bool fixedRate in new[]{false,true})
        {
            string name=$"{codec}-{container}-{(fixedRate?"fixed":"variable")}";
            try
            {
                var s=Config(name);s.Codec=codec;s.Container=container;s.FixedFps=fixedRate;s.KeyframeInterval=.05m;s.Quality=fixedRate?0:100;
                string input=Path.Combine(directory,name+".input.mkv"),encoded=Path.Combine(directory,name+".encoded.mkv"),output=Path.Combine(directory,name+"."+container),decoded=Path.Combine(directory,name+".bgr");
                var expected=new List<byte>();using(var stream=File.Create(input)){var pipe=new RawVideoPipe(stream,64,48,60);for(int i=0;i<8;i++){var pixels=Pattern(64,48,i);expected.AddRange(Rgb(pixels));pipe.Frame(pixels,TimeSpan.FromSeconds((!fixedRate&&container=="mkv"?new[]{0,1,3,4,7,9,10,12}[i]:i)/60.0));}}
                var args=new List<string>{"-v","error","-i",input};args.AddRange(DirectEncoderOptions.Build(s));args.Add(encoded);var result=await RecordingSession.RunFfmpeg(args);if(result.Code!=0)throw new Exception(result.Log);
                result=await RecordingSession.RunFfmpeg(new[]{"-v","error","-i",encoded,"-map","0:v","-c:v","copy",output});if(result.Code!=0)throw new Exception(result.Log);
                result=await RecordingSession.RunFfmpeg(new[]{"-v","error","-i",output,"-map","0:v","-an","-pix_fmt","bgr24","-fps_mode","passthrough","-f","rawvideo",decoded});if(result.Code!=0)throw new Exception(result.Log);
                if(!File.ReadAllBytes(decoded).AsSpan().SequenceEqual(expected.ToArray()))throw new Exception("RGB pixels/frame count differ from original");
                File.Delete(input);File.Delete(encoded);File.Delete(decoded);results.Add(new{name="Exact RGB roundtrip / 8 frames / "+name,passed=true,path=output});
            }
            catch(Exception e){results.Add(new{name="Exact RGB roundtrip / "+name,passed=false,error=e.ToString()});}Save();
        }
        foreach(string codec in new[]{"FFV1","UtVideo"})
        {
            try
            {
                var s=Config("session-"+codec);s.Codec=codec;s.Container="mkv";s.FixedFps=true;s.Fps=30;
                var source=new Scene();using var session=new DirectRecordingSession(s,()=>source);var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,path)=>done.TrySetResult((ok,path));
                session.Start();await Task.Delay(300);session.TogglePause();session.MoveArea(new Rectangle(s.Area.X+1,s.Area.Y,64,48));await Task.Delay(120);session.TogglePause();await Task.Delay(300);session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(20));if(!result.Item1)throw new Exception(result.Item2);
                string path=result.Item2.Split('\n')[0],decoded=path+".bgr";var decode=await RecordingSession.RunFfmpeg(new[]{"-v","error","-i",path,"-map","0:v","-an","-pix_fmt","bgr24","-fps_mode","passthrough","-f","rawvideo",decoded});if(decode.Code!=0)throw new Exception(decode.Log);
                var frames=File.ReadAllBytes(decoded);byte[] a=Rgb(Pattern(64,48)),b=Rgb(Pattern(64,48,1));bool sawA=false,sawB=false;
                for(int i=0;i<frames.Length;i+=a.Length){var frame=frames.AsSpan(i,a.Length);if(frame.SequenceEqual(a))sawA=true;else if(frame.SequenceEqual(b))sawB=true;else throw new Exception("Session changed RGB values");}
                if(!sawA||!sawB)throw new Exception("Pause/movement image phases missing");File.Delete(decoded);results.Add(new{name="Actual recording pipeline / pause and move / RGB pixels / "+codec,passed=true,path});
            }
            catch(Exception e){results.Add(new{name="Actual recording pipeline / "+codec,passed=false,error=e.ToString()});}Save();
        }
        foreach(string codec in new[]{"FFV1","UtVideo"})foreach(string container in new[]{"mkv","avi"})
        {
            try
            {
                string source=Path.Combine(directory,$"{codec}-{container}-fixed.{container}");
                foreach(string audio in new[]{"aac","libmp3lame"})
                {
                    string file=Path.Combine(directory,$"{codec}-{container}-{audio}.{container}");var result=await RecordingSession.RunFfmpeg(new[]{"-v","error","-i",source,"-f","lavfi","-i","sine=frequency=440:sample_rate=44100:duration=0.2","-map","0:v","-map","1:a","-c:v","copy","-c:a",audio,"-ac","2","-ar","44100","-shortest",file});if(result.Code!=0)throw new Exception(result.Log);
                    string decoded=file+".bgr";result=await RecordingSession.RunFfmpeg(new[]{"-v","error","-i",file,"-map","0:v","-an","-pix_fmt","bgr24","-fps_mode","passthrough","-f","rawvideo",decoded});if(result.Code!=0)throw new Exception(result.Log);
                    var expected=Enumerable.Range(0,8).SelectMany(i=>Rgb(Pattern(64,48,i))).ToArray();if(!File.ReadAllBytes(decoded).AsSpan().SequenceEqual(expected))throw new Exception("Audio mux changed video pixels/frames");File.Delete(decoded);
                    result=await RecordingSession.RunFfmpeg(new[]{"-v","error","-i",file,"-map","0:a","-vn","-f","null","-"});if(result.Code!=0)throw new Exception(result.Log);
                }
                results.Add(new{name="AAC and MP3 mux / RGB intact / "+codec+"-"+container,passed=true});
            }
            catch(Exception e){results.Add(new{name="Audio mux / "+codec+"-"+container,passed=false,error=e.ToString()});}Save();
        }
    }
    sealed class Scene : DirectRecordingSession.IFrameSource
    {
        int phase;
        public int Read(byte[] pixels){Pattern(64,48,Volatile.Read(ref phase)).CopyTo(pixels,0);return 1;}
        public void MoveTo(Point point)=>Interlocked.Exchange(ref phase,1);
        public void Dispose(){}
    }
}
