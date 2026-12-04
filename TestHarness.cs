using System.Text.Json;
using System.Diagnostics;

namespace FreedomSnapRec;
internal sealed class TestHarness : Form
{
    readonly string directory;
    readonly System.Windows.Forms.Timer ticker=new(){Interval=16};
    int frame;
    public TestHarness(string directory)
    {
        this.directory=Path.GetFullPath(directory);Directory.CreateDirectory(this.directory);
        AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.Manual;Location=new Point(150,180);
        ClientSize=new Size(640,360);Text="FreedomSnapRec 검증용 화면";TopMost=true;DoubleBuffered=true;
        ticker.Tick+=(s,e)=>{frame++;Invalidate();};ticker.Start();
        Shown+=async(s,e)=>await Run();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.FromArgb(20,35,50));
        using var font=new Font("Consolas",40,FontStyle.Bold);
        e.Graphics.DrawString($"FRAME {frame:D6}",font,Brushes.White,30,80);
        e.Graphics.FillRectangle(Brushes.Cyan,(frame*7)%580,240,60,60);
    }
    async Task Run()
    {
        var results=new List<object>();
        try
        {
            var ini=new Settings(Path.Combine(directory,"test.ini")){Area=new Rectangle(PointToScreen(Point.Empty),ClientSize),OutputFolder=directory,Mode="화면만",Hardware=false,Fps=60,FixedFps=false};
            ini.Presets["검증 영역"]=ini.Area;ini.StartKey="Ctrl+Alt+F7";ini.Save();var reload=new Settings(ini.ConfigPath);
            if(reload.Area!=ini.Area||reload.StartKey!=ini.StartKey||reload.Presets["검증 영역"]!=ini.Area)throw new Exception("INI roundtrip failed");
            results.Add(new{test="INI persistence",passed=true});
            using(var area=new AreaForm(ini.Area)){if(area.CaptureArea!=ini.Area)throw new Exception("Area interior mismatch");}
            results.Add(new{test="Exact interior geometry",passed=true});
            using var capture=new RecordingSession(ini);
            var finished=new TaskCompletionSource<(bool Ok,string Path)>(TaskCreationOptions.RunContinuationsAsynchronously);
            capture.Completed+=(ok,path)=>finished.TrySetResult((ok,path));
            capture.Start();await Task.Delay(2500);capture.TogglePause();await Task.Delay(500);capture.TogglePause();await Task.Delay(1500);capture.Stop();
            var output=await finished.Task.WaitAsync(TimeSpan.FromSeconds(45));if(!output.Ok)throw new Exception(output.Path);
            var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"tools","ffprobe.exe")){RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true};
            foreach(var a in new[]{"-v","error","-count_frames","-show_streams","-show_format","-of","json",output.Path})info.ArgumentList.Add(a);
            using var p=Process.Start(info)!;var json=await p.StandardOutput.ReadToEndAsync();var errors=await p.StandardError.ReadToEndAsync();await p.WaitForExitAsync();if(p.ExitCode!=0)throw new Exception(errors);
            using var doc=JsonDocument.Parse(json);var stream=doc.RootElement.GetProperty("streams")[0];
            int frames=int.Parse(stream.GetProperty("nb_read_frames").GetString()!);
            if(stream.GetProperty("width").GetInt32()!=640||stream.GetProperty("height").GetInt32()!=360||frames<30)throw new Exception("Capture size/frame count invalid");
            File.WriteAllText(Path.Combine(directory,"capture-probe.json"),json);
            results.Add(new{test="H264 GPU capture / CPU encoding / pause / resume",passed=true,frames,file=output.Path});
            foreach(var container in new[]{"avi","mkv"})
            {
                string target=Path.Combine(directory,"container-test."+container);
                var r=await RecordingSession.RunFfmpeg(new[]{"-hide_banner","-y","-i",output.Path,"-c:v","copy","-an",target});
                if(r.Code!=0)throw new Exception(r.Log);results.Add(new{test=container+" remux",passed=true});
            }
            var decode=await RecordingSession.RunFfmpeg(new[]{"-hide_banner","-i",output.Path,"-f","null","-"});
            if(decode.Code!=0)throw new Exception(decode.Log);results.Add(new{test="Full video decode",passed=true});
            var content=await RecordingSession.RunFfmpeg(new[]{"-hide_banner","-i",output.Path,"-vf","signalstats,metadata=print","-frames:v","90","-f","null","-"});
            var luminance=System.Text.RegularExpressions.Regex.Matches(content.Log,@"lavfi.signalstats.YAVG=([\d.]+)").Select(m=>double.Parse(m.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            if(content.Code!=0 || luminance.Length==0 || luminance.Max()<20)throw new Exception("CAPTURE_BLACK: 파일은 생성됐지만 검증 화면이 캡처되지 않았습니다.");
            results.Add(new{test="Non-black captured fixture",passed=true});
        }
        catch(Exception e){results.Add(new{test="Failure",passed=false,error=e.ToString()});Environment.ExitCode=1;}
        File.WriteAllText(Path.Combine(directory,"test-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        ticker.Dispose();Close();
    }
}
