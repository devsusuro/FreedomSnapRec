using System.Text.Json;
using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
namespace FreedomSnapRec;
internal sealed class DirectCaptureTests : Form
{
    readonly string directory;readonly bool synthetic;int tick;
    readonly System.Windows.Forms.Timer animation=new(){Interval=16};
    internal DirectCaptureTests(string directory,bool synthetic=false)
    {
        this.directory=Path.GetFullPath(directory);this.synthetic=synthetic;Directory.CreateDirectory(this.directory);
        Text="FreedomSnapRec 녹화 경로 검사";StartPosition=FormStartPosition.Manual;Location=new Point(100,150);ClientSize=new Size(600,448);
        animation.Tick+=(s,e)=>{tick++;Invalidate();};Shown+=async(s,e)=>await Run();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.FromArgb(235,240,250));using var brush=new SolidBrush(Color.FromArgb(220,50,30));e.Graphics.FillRectangle(brush,(tick*5)%500,80,100,100);
        TextRenderer.DrawText(e.Graphics,"FreedomSnapRec TEST "+tick,new Font("Consolas",24),new Point(20,20),Color.DarkBlue);
    }
    async Task Run()
    {
        var results=new List<object>();animation.Start();await Task.Delay(200);
        foreach(var (api,vendor,container,sound,fixedRate) in new[]{("WindowsGraphicsCapture","AMD","mp4",false,true),("DesktopDuplication","AMD","mp4",false,true),("WindowsGraphicsCapture","AMD","mp4",true,true),("WindowsGraphicsCapture","CPU","avi",false,true),("WindowsGraphicsCapture","AMD","mkv",true,false)})
        {
            var settings=new Settings(Path.Combine(directory,"test.ini")){EncodingMode="Direct",DirectEncoder=vendor,CaptureApi=api,Codec="H264",Container=container,Mode=sound?"화면+소리":"화면만",Area=new Rectangle(PointToScreen(Point.Empty),ClientSize),Fps=60,KeyframeUnit="Frames",KeyframeInterval=30,FixedFps=fixedRate,OutputFolder=directory};
            using var session=synthetic?new DirectRecordingSession(settings,()=>new SyntheticSource(settings.Area.Size,motion:fixedRate)):new DirectRecordingSession(settings);var finished=new TaskCompletionSource<(bool Ok,string Path)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,path)=>finished.TrySetResult((ok,path));
            try
            {
                using var enumerator=new MMDeviceEnumerator();using var output=enumerator.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);using var playback=new WasapiOut(output,AudioClientShareMode.Shared,true,100);
                if(sound)playback.Init(new SignalGenerator(48000,2){Gain=.06,Frequency=440,Type=SignalGeneratorType.Sin}.ToWaveProvider());
                session.Start();if(sound)playback.Play();await Task.Delay(1000);session.TogglePause();var paused=session.Elapsed;await Task.Delay(400);if(session.Elapsed!=paused)throw new Exception("Pause clock changed");session.TogglePause();await Task.Delay(800);if(sound)playback.Stop();session.Stop();
                var result=await finished.Task.WaitAsync(TimeSpan.FromSeconds(30));if(!result.Ok)throw new Exception(result.Path);
                string path=result.Path.Split('\n')[0];var brightness=await RecordingSession.RunFfmpeg(new[]{"-hide_banner","-i",path,"-vf","signalstats,metadata=print","-frames:v","1","-an","-f","null","-"});
                if(synthetic&&!fixedRate&&session.Frames>3)throw new Exception("Static VFR frames not suppressed");
                var probeInfo=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"tools","ffprobe.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
                foreach(var arg in new[]{"-v","error","-show_entries","stream=codec_type,duration:format=duration","-of","json",path})probeInfo.ArgumentList.Add(arg);
                using(var probe=Process.Start(probeInfo)!){var json=await probe.StandardOutput.ReadToEndAsync();await probe.WaitForExitAsync();using var doc=JsonDocument.Parse(json);double duration=double.Parse(doc.RootElement.GetProperty("format").GetProperty("duration").GetString()!,System.Globalization.CultureInfo.InvariantCulture);if(Math.Abs(duration-session.Elapsed.TotalSeconds)>.15)throw new Exception("Recording length / pause exclusion mismatch");}
                var match=System.Text.RegularExpressions.Regex.Match(brightness.Log,@"YAVG=(\d+(\.\d+)?)");if(!match.Success||double.Parse(match.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture)<20)throw new Exception("Capture is black / known test window not visible");
                if(sound){var tone=await RecordingSession.RunFfmpeg(new[]{"-hide_banner","-i",path,"-vn","-af","volumedetect","-f","null","-"});var max=System.Text.RegularExpressions.Regex.Match(tone.Log,@"max_volume: (-?\d+(\.\d+)?) dB");if(!max.Success||double.Parse(max.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture)<-45)throw new Exception("Loopback tone missing");}
                if(Directory.EnumerateFiles(directory,"*.format.txt").Any())throw new Exception("Recording created unwanted TXT");
                results.Add(new{api,vendor,container,sound,source=synthetic?"synthetic":"desktop",passed=true,path,elapsed=session.Elapsed.TotalSeconds,frames=session.Frames});
            }
            catch(Exception e){results.Add(new{api,vendor,container,sound,source=synthetic?"synthetic":"desktop",passed=false,error=e.ToString()});}
        }
        animation.Stop();File.WriteAllText(Path.Combine(directory,"capture-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));Close();
    }
    sealed class SyntheticSource : DirectRecordingSession.IFrameSource
    {
        readonly Size size;readonly bool motion;readonly Stopwatch elapsed=Stopwatch.StartNew();double last=-1;int n;
        internal SyntheticSource(Size size,bool motion){this.size=size;this.motion=motion;}
        public int Read(byte[] pixels)
        {
            double now=elapsed.Elapsed.TotalSeconds;if(now-last<1.0/60)return 0;last=now;n++;
            for(int y=0;y<size.Height;y++)for(int x=0;x<size.Width;x++){int at=(y*size.Width+x)*4;pixels[at]=(byte)(y<100?80:180);pixels[at+1]=(byte)(y<100?80:180);pixels[at+2]=(byte)(y<100?220:180);pixels[at+3]=255;}
            if(motion){int left=n*5%(size.Width-50);for(int y=120;y<170;y++)for(int x=left;x<left+50;x++){int at=(y*size.Width+x)*4;pixels[at]=20;pixels[at+1]=220;pixels[at+2]=20;}}
            return 1;
        }
        public void Dispose(){}
        public void MoveTo(Point location){}
    }
}
