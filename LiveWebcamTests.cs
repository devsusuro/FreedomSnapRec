using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class LiveWebcamTests
{
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,F)!.GetValue(o)!;
    static void Pump(Task t){var until=DateTime.UtcNow.AddSeconds(75);while(!t.IsCompleted&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}if(!t.IsCompleted)throw new TimeoutException();t.GetAwaiter().GetResult();}
    static async Task Wait(Func<bool> ready){var until=DateTime.UtcNow.AddSeconds(5);while(!ready()&&DateTime.UtcNow<until)await Task.Delay(15);if(!ready())throw new TimeoutException();}
    static Settings Config(string root,string name)
    {
        string dir=Path.Combine(root,name);Directory.CreateDirectory(dir);return new Settings(Path.Combine(dir,"test.ini")){OutputFolder=dir,Area=new(80,80,160,120),Mode="화면만",SystemAudio=false,Microphone=false,Webcam=true,WebcamSize=50,WebcamHeightSize=50,WebcamSaveMode="Overlay",Codec="FFV1",Container="mkv",EncodingMode="Direct",Fps=30,FixedFps=false};
    }
    static AudioCaptureSession Audio(Settings s,string p)=>new(s,p,Array.Empty<WaveFormat>());
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        void Check(string name,Action run){try{run();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"live-webcam-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        foreach(bool automatic in new[]{false,true})foreach(bool initiallyOn in new[]{false,true})Check($"{(automatic?"Automatic":"Direct")} / initially {(initiallyOn?"ON":"OFF")} / screen first / delayed camera / VFR ON-OFF-ON pixels",()=>Pump(Task.Run(async()=>
        {
            var s=Config(root,$"overlay-{automatic}-{initiallyOn}");s.Webcam=initiallyOn;if(automatic){s.EncodingMode="Automatic";s.Codec="H264";s.Container="mp4";s.Hardware=false;}
            using var release=new ManualResetEventSlim();var camera=new Camera();int opens=0;
            IWebcamFrames Open(Settings _){Interlocked.Increment(ref opens);if(!release.Wait(6000))throw new IOException("test camera gate timeout");return camera;}
            using IRecordingSession session=automatic?new RecordingSession(s,Audio,Open,()=>new ScreenFrames()):new DirectRecordingSession(s,()=>new ScreenFrames(),Audio,Open);
            var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));
            var start=Task.Run(session.Start);await start.WaitAsync(TimeSpan.FromSeconds(5));if(!session.Active||release.IsSet)throw new Exception("Screen waited for camera");await Task.Delay(300);double before=session.Elapsed.TotalSeconds-.12;
            if(!initiallyOn){if(opens!=0)throw new Exception("Initially OFF opened camera");((IWebcamInputControl)session).SetWebcamInput(true);}
            await Wait(()=>opens==1);release.Set();await Wait(()=>camera.Reads>=4);await Task.Delay(100);double on=session.Elapsed.TotalSeconds-.06;
            ((IWebcamInputControl)session).SetWebcamInput(false);await Task.Delay(250);double off=session.Elapsed.TotalSeconds-.08;
            session.TogglePause();double paused=session.Elapsed.TotalSeconds;await Task.Delay(150);if(Math.Abs(paused-session.Elapsed.TotalSeconds)>.01)throw new Exception("Pause clock");session.TogglePause();
            ((IWebcamInputControl)session).SetWebcamInput(true);await Task.Delay(250);double again=session.Elapsed.TotalSeconds-.08;await Task.Delay(150);session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(30));if(!result.Item1)throw new Exception(result.Item2);if(opens!=1)throw new Exception("Toggle reopened input");
            string file=Directory.GetFiles(s.OutputFolder,"*."+s.Container).Single();var pixels=await Decode(file);AssertPixel(pixels,before,false);AssertPixel(pixels,on,true);AssertPixel(pixels,off,false);AssertPixel(pixels,again,true);
            File.WriteAllText(Path.Combine(s.OutputFolder,"timeline.json"),JsonSerializer.Serialize(new{screenOnly=before,webcamOn=on,webcamOff=off,webcamOnAgain=again,opens,screenFrames=session.Frames}));
        })));
        foreach(bool failureAtStart in new[]{true,false})Check("Camera "+(failureAtStart?"initialization":"input")+" failure warns without stopping screen",()=>Pump(Task.Run(async()=>
        {
            var s=Config(root,"failure-"+failureAtStart);var notices=new ConcurrentQueue<string>();var cam=new Camera(failAfter:10);
            using var session=new DirectRecordingSession(s,()=>new ScreenFrames(),Audio,_=>failureAtStart?throw new IOException("camera init test"):cam);var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);session.Message+=notices.Enqueue;session.Completed+=(ok,_)=>done.TrySetResult(ok);session.Start();await Wait(()=>notices.Any(m=>m.Contains("화면만")));await Task.Delay(150);if(!session.Active||done.Task.IsCompleted)throw new Exception("Webcam failure stopped screen");session.Stop();if(!await done.Task.WaitAsync(TimeSpan.FromSeconds(20)))throw new Exception("Screen not saved");await Decode(Directory.GetFiles(s.OutputFolder,"*.mkv").Single());
        })));
        foreach(string saveMode in new[]{"Overlay","Separate"})Check(saveMode+": stop during camera preparation returns promptly and disposes late input",()=>Pump(Task.Run(async()=>
        {
            var s=Config(root,"stop-pending-"+saveMode);s.WebcamSaveMode=saveMode;using var release=new ManualResetEventSlim();var cam=new Camera();
            using var session=new DirectRecordingSession(s,()=>new ScreenFrames(),Audio,_=>{release.Wait(5000);return cam;});var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,_)=>done.TrySetResult(ok);session.Start();await Task.Delay(150);session.Stop();if(!await done.Task.WaitAsync(TimeSpan.FromSeconds(4)))throw new Exception("Screen finalization failed");if(release.IsSet)throw new Exception("Bad test gate");release.Set();await Wait(()=>cam.Disposed);await Wait(()=>Directory.GetFiles(s.OutputFolder,"*_wcam*").Length==0);if(Directory.GetFiles(s.OutputFolder,"*_wcam*").Length!=0)throw new Exception("Late camera left files");
        })));
        foreach(bool only in new[]{false,true})Check((only?"Webcam only":"Separate webcam")+": OFF records black and preserves timeline",()=>Pump(Task.Run(async()=>
        {
            var s=Config(root,"separate-"+only);s.Codec="H264";s.Container="mp4";s.WebcamSaveMode="Separate";s.FixedFps=true;if(only)s.CaptureTarget="Webcam";
            var camera=new Camera();using IRecordingSession session=only?new WebcamOnlySession(s,_=>camera,Audio):new DirectRecordingSession(s,()=>new ScreenFrames(),Audio,_=>camera);var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();await Wait(()=>camera.Reads>=6);await Task.Delay(100);double on=session.Elapsed.TotalSeconds-.06;
            ((IWebcamInputControl)session).SetWebcamInput(false);await Task.Delay(250);double off=session.Elapsed.TotalSeconds-.08;session.TogglePause();await Task.Delay(120);session.TogglePause();((IWebcamInputControl)session).SetWebcamInput(true);await Task.Delay(250);double again=session.Elapsed.TotalSeconds-.08;await Task.Delay(120);session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(25));if(!result.Item1)throw new Exception(result.Item2);
            var file=Directory.GetFiles(s.OutputFolder,"*_wcam.mp4").Single();var pixels=await Decode(file,64,48);AssertPixel(pixels,on,true,64,48,20,20);AssertPixel(pixels,off,false,64,48,20,20);AssertPixel(pixels,again,true,64,48,20,20);
        })));
        Check("Shared preview input survives OFF and is reused on ON",()=>Pump(SharedPreview(root)));
        Check("Main icon, F11 and global webcam shortcut remain usable while recording",()=>
        {
            foreach(string target in new[]{"Rectangle","Webcam"})
            {
                var s=Config(root,"ui-"+target);s.CaptureTarget=target;using var main=new MainForm(s,preview:true);main.WebcamProbe=()=>true;main.DetectWebcam();var fake=new FakeSession();typeof(MainForm).GetField("session",F)!.SetValue(main,fake);main.Show();typeof(MainForm).GetMethod("UpdateRecordingVisual",F)!.Invoke(main,null);
                var allInputs=Field<Dictionary<string,Control>>(main,"inputs");foreach(var c in allInputs.Values)c.Enabled=false;typeof(MainForm).GetMethod("RefreshLiveAudioControls",F)!.Invoke(main,null);var button=(CheckBox)allInputs["Webcam"];if(!button.Enabled)throw new Exception("Webcam button disabled");button.Checked=false;if(fake.Enabled)throw new Exception("Icon OFF");main.HandleFunctionKey(Keys.F11);if(!fake.Enabled)throw new Exception("Local ON");var message=Message.Create(main.Handle,0x312,(IntPtr)15,IntPtr.Zero);typeof(MainForm).GetMethod("WndProc",F)!.Invoke(main,[message]);if(fake.Enabled)throw new Exception("Global OFF");fake.Active=false;main.Close();
            }
        });
        Check("Keyframe layout, reset keeps unit and help begins with the automatic interval example",()=>
        {
            foreach(string language in new[]{"ko-KR","en-US"})
            {
                var settings=Config(root,"keyframe-"+language);settings.Language=language;
                using var main=new MainForm(settings,preview:true);main.Show();
                var inputs=Field<Dictionary<string,Control>>(main,"inputs");
                var number=(NumericUpDown)inputs["KeyframeInterval"];var unit=(ComboBox)inputs["KeyframeUnit"];
                var reset=(Button)main.Controls.Find("keyframeReset",true).Single();
                unit.SelectedIndex=1;number.Value=120;reset.PerformClick();
                int minimum=TextRenderer.MeasureText("0.000",number.Font,Size.Empty,TextFormatFlags.NoPadding).Width+SystemInformation.VerticalScrollBarWidth+8;
                if(number.Width<Math.Max(65,minimum)||number.Width>=130||number.Value!=0||unit.SelectedIndex!=1)
                    throw new Exception("Keyframe reset or field width");
                var row=number.Parent!.Parent!;
                var controls=reset.Parent!.Controls.Cast<Control>().Where(c=>c.Visible).Prepend(number);
                var bounds=controls.Select(control=>row.RectangleToClient(control.RectangleToScreen(control.ClientRectangle))).OrderBy(rect=>rect.Left).ToArray();
                for(int i=0;i<bounds.Length;i++)
                {
                    if(bounds[i].Left<0||bounds[i].Right>row.ClientSize.Width)throw new Exception("Keyframe overflow");
                    if(i>0&&bounds[i-1].Right>bounds[i].Left)throw new Exception("Keyframe overlap");
                }
                using var help=new HelpService();
                string example=help.Read("keyframe","").Split('\n',StringSplitOptions.RemoveEmptyEntries).First();
                if(language=="ko-KR"? !example.Contains("5초")||!example.Contains("1초"):
                    !example.Contains("5 seconds")||!example.Contains("1 second"))throw new Exception("Missing automatic interval example");
                var panel=Field<MainSettingsPanel>(main,"panel");
                panel.TrackVerticalScroll(row.Top-panel.AutoScrollPosition.Y);
                using var bmp=new Bitmap(main.Width,main.Height);main.DrawToBitmap(bmp,new(Point.Empty,main.Size));bmp.Save(Path.Combine(root,language+"-keyframe.png"));main.Close();
            }
        });
    }
    static async Task SharedPreview(string root)
    {
        var s=Config(root,"shared");int opens=0;using var preview=new WebcamLivePreview{SourceFactory=_=>{Interlocked.Increment(ref opens);return new Camera();}};
        var until=DateTime.UtcNow.AddSeconds(5);while(preview.Window?.Visible!=true&&DateTime.UtcNow<until){preview.Update(s,s.Area,false,true);await Task.Delay(20);}if(preview.Window?.Visible!=true)throw new Exception("Preview not ready");
        using var session=new DirectRecordingSession(s,()=>new ScreenFrames(),Audio,preview.Acquire);var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,_)=>done.TrySetResult(ok);session.Start();await Task.Delay(200);session.SetWebcamInput(false);preview.Update(s,s.Area,true,false);await Task.Delay(200);session.SetWebcamInput(true);preview.Update(s,s.Area,true,true);await Task.Delay(200);session.Stop();if(!await done.Task.WaitAsync(TimeSpan.FromSeconds(20))||opens!=1)throw new Exception("Input was closed/reopened");
    }
    static async Task<byte[]> Decode(string file,int w=160,int h=120)
    {
        string raw=file+".rgb";var r=await RecordingSession.RunFfmpeg(["-v","error","-i",file,"-vf","fps=30","-pix_fmt","rgb24","-f","rawvideo",raw],20);if(r.Code!=0)throw new Exception(r.Log);var bytes=File.ReadAllBytes(raw);if(bytes.Length<w*h*3)throw new Exception("No decoded frames");return bytes;
    }
    static void AssertPixel(byte[] bytes,double time,bool green,int w=160,int h=120,int x=140,int y=100)
    {
        int frame=Math.Clamp((int)(time*30),0,bytes.Length/(w*h*3)-1),at=(frame*w*h+y*w+x)*3;bool found=bytes[at+1]>150&&bytes[at]<70;if(found!=green)throw new Exception($"Pixel at {time:0.000}: RGB {bytes[at]},{bytes[at+1]},{bytes[at+2]}, expected green={green}");
    }
    sealed class ScreenFrames:DirectRecordingSession.IFrameSource
    {
        bool first=true;public int Read(byte[] pixels){if(!first)return 0;first=false;for(int i=0;i<pixels.Length;i+=4){pixels[i]=10;pixels[i+1]=10;pixels[i+2]=10;pixels[i+3]=255;}return 1;}public void MoveTo(Point p){}public void Dispose(){}
    }
    sealed class Camera(int failAfter=int.MaxValue):IWebcamFrames
    {
        internal int Reads;internal volatile bool Disposed;public int Width=>64;public int Height=>48;public int Fps=>30;
        public async Task Read(byte[] pixels,CancellationToken token){await Task.Delay(30,token);if(Interlocked.Increment(ref Reads)>failAfter)throw new IOException("camera input test");for(int i=0;i<pixels.Length;i+=4){pixels[i]=0;pixels[i+1]=220;pixels[i+2]=0;pixels[i+3]=255;}}
        public void Dispose()=>Disposed=true;
    }
    sealed class FakeSession:IRecordingSession,IWebcamInputControl
    {
        public bool Active{get;set;}=true;public bool Paused=>false;public bool Finalizing=>false;public int Frames=>1;public TimeSpan Elapsed=>TimeSpan.Zero;public bool CanSetWebcamInput=>Active;internal bool Enabled=true;
        public event Action<string>? Message{add{}remove{}}public event Action<bool,string>? Completed{add{}remove{}}
        public void SetWebcamInput(bool enabled)=>Enabled=enabled;public void Start(){}public void Stop()=>Active=false;public void TogglePause(){}public void MoveArea(Rectangle a){}public void Dispose(){}
    }
}
