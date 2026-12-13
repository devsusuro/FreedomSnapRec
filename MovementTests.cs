using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using ScreenRecorderLib;
namespace FreedomSnapRec;
internal static class MovementTests
{
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_test_movement();
    internal static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action test){try{test();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}}
        Check("Recording arrow movement / clamp / resize lock / save lock",()=>
        {
            var bounds=new Rectangle(-100,100,800,600);using var area=new AreaForm(new Rectangle(-100,100,320,240)){Locked=true,MovementBounds=bounds};
            void Key(Keys key)=>typeof(Control).GetMethod("OnKeyDown",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(area,new object[]{new KeyEventArgs(key)});
            void Up(Keys key)=>typeof(Control).GetMethod("OnKeyUp",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(area,new object[]{new KeyEventArgs(key)});
            Key(Keys.Left);Up(Keys.Left);if(area.CaptureArea.X!=-100)throw new Exception("Left boundary not clamped");
            Key(Keys.Right);Up(Keys.Right);if(area.CaptureArea.X!=-99||area.CaptureArea.Size!=new Size(320,240))throw new Exception("Recording tap movement / size");
            if(area.CornerAt(new Point(area.Width-5,area.Height-5))!=0)throw new Exception("Recording allows resize");
            var start=area.Bounds;typeof(AreaForm).GetField("resizeCorner",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(area,1);
            typeof(Control).GetMethod("OnMouseMove",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(area,new object[]{new MouseEventArgs(MouseButtons.Left,0,area.Width-2,area.Height-2,0)});
            if(area.Bounds!=start)throw new Exception("Resize begun before recording changes encoded dimensions");
            typeof(AreaForm).GetField("resizeCorner",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(area,0);
            area.Paused=true;Key(Keys.Down);Up(Keys.Down);if(area.CaptureArea.Y!=101)throw new Exception("Pause movement blocked");
            area.MovementLocked=true;var before=area.CaptureArea;Key(Keys.Right);Up(Keys.Right);if(area.CaptureArea!=before)throw new Exception("Saving allows movement");
            var clamped=CaptureMovement.Clamp(new Rectangle(9999,9999,320,240),bounds);if(clamped.Right!=bounds.Right||clamped.Bottom!=bounds.Bottom)throw new Exception("Boundary clamp");
        });
        Check("Native cached monitor frame follows position / negative coordinates",()=>{int hr=rr_test_movement();if(hr<0)throw new Exception($"Native movement test 0x{hr:X8}");});
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            // Same output crop-update API as the legacy DisplayRecordingSource, using an image
            // fixture so verification does not require desktop capture permissions.
            var imagePath=Path.Combine(directory,"red-blue.bmp");using(var bitmap=new Bitmap(640,240))using(var g=Graphics.FromImage(bitmap)){g.Clear(Color.Red);g.FillRectangle(Brushes.Blue,320,0,320,240);bitmap.Save(imagePath);}
            var path=Path.Combine(directory,"legacy-moving.mp4");var source=new ImageRecordingSource(imagePath);
            var options=RecorderOptions.Default;options.SourceOptions.RecordingSources.Add(source);options.AudioOptions.IsAudioEnabled=false;options.OutputOptions.SourceRect=new ScreenRect(0,0,320,240);options.VideoEncoderOptions.Framerate=30;options.VideoEncoderOptions.IsFixedFramerate=true;options.VideoEncoderOptions.IsHardwareEncodingEnabled=false;
            using var recorder=Recorder.CreateRecorder(options);var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            recorder.OnStatusChanged+=(s,e)=>{if(e.Status==RecorderStatus.Recording)ready.TrySetResult();};recorder.OnRecordingFailed+=(s,e)=>{var ex=new Exception(e.Error);ready.TrySetException(ex);done.TrySetException(ex);};recorder.OnRecordingComplete+=(s,e)=>done.TrySetResult();
            recorder.Record(path);await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));await Task.Delay(500);
            if(!recorder.GetDynamicOptionsBuilder().SetDynamicOutputOptions(new DynamicOutputOptions{SourceRect=new ScreenRect(320,0,320,240)}).Apply())throw new Exception("Dynamic crop rejected");
            await Task.Delay(700);recorder.Stop();await done.Task.WaitAsync(TimeSpan.FromSeconds(10));await Task.Delay(150);
            await VerifyColors(path,.1,.9);results.Add(new{name="Legacy dynamic crop changes recorded pixels without resizing",passed=true,path});
        }
        catch(Exception e){results.Add(new{name="Legacy dynamic crop changes recorded pixels without resizing",passed=false,error=e.ToString()});}
        foreach(var vendor in new[]{"CPU","AMD"})
        {
            try
            {
                var monitor=Screen.PrimaryScreen!.Bounds;var initial=new Rectangle(monitor.X+20,monitor.Y+20,320,240);
                var settings=new Settings(Path.Combine(directory,"direct.ini")){EncodingMode="Direct",DirectEncoder=vendor,Mode="화면만",Area=initial,Fps=30,KeyframeUnit="Frames",KeyframeInterval=30,OutputFolder=directory};
                var source=new PositionScene(initial.Location);using var session=new DirectRecordingSession(settings,()=>source);
                var done=new TaskCompletionSource<(bool Ok,string Path)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,path)=>done.TrySetResult((ok,path));
                session.Start();await Task.Delay(500);session.TogglePause();
                session.MoveArea(new Rectangle(initial.X+100,initial.Y,320,240));await Task.Delay(250);session.TogglePause();await Task.Delay(700);session.Stop();
                var completed=await done.Task.WaitAsync(TimeSpan.FromSeconds(15));if(!completed.Ok)throw new Exception(completed.Path);
                string path=completed.Path.Split('\n')[0];await VerifyColors(path,.1,.9);
                if(source.Location.X!=initial.X+100)throw new Exception("Queued position not applied on capture worker");
                results.Add(new{name=vendor+" move while paused / recorded pixels / static VFR",passed=true,path});
            }
            catch(Exception e){results.Add(new{name=vendor+" move while paused / recorded pixels / static VFR",passed=false,error=e.ToString()});}
        }
        File.WriteAllText(Path.Combine(directory,"movement-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
    static async Task VerifyColors(string path,double before,double after)
    {
        async Task<double> V(double seconds)
        {
            var result=await RecordingSession.RunFfmpeg(new[]{"-hide_banner","-i",path,"-vf",$"fps=30,select='eq(n,{(int)Math.Round(seconds*30)})',signalstats,metadata=print","-frames:v","1","-an","-f","null","-"});
            var match=System.Text.RegularExpressions.Regex.Match(result.Log,@"VAVG=(\d+(\.\d+)?)");if(result.Code!=0||!match.Success)throw new Exception(result.Log);return double.Parse(match.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture);
        }
        if(await V(before)<180||await V(after)>140)throw new Exception("Red to blue crop change was not recorded");
    }
    sealed class PositionScene : DirectRecordingSession.IFrameSource
    {
        readonly Point original;bool changed=true;internal Point Location;
        internal PositionScene(Point original){this.original=original;Location=original;}
        public int Read(byte[] pixels){if(!changed)return 0;changed=false;bool red=Location==original;for(int at=0;at<pixels.Length;at+=4){pixels[at]=(byte)(red?0:255);pixels[at+1]=0;pixels[at+2]=(byte)(red?255:0);pixels[at+3]=255;}return 1;}
        public void MoveTo(Point location){Location=location;changed=true;}
        public void Dispose(){}
    }
}
