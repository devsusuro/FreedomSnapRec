using System.Diagnostics;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class GameFpsLiveCheck
{
    internal static void Run(int pid,string root)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var result=new Dictionary<string,object?>();
        try{
            var target=WindowCapture.Enumerate(includeUnresponsive:true).Where(w=>w.ProcessId==pid).OrderByDescending(w=>(long)w.Bounds.Width*w.Bounds.Height).FirstOrDefault()??throw new IOException("Game window unavailable.");
            var s=new Settings(Path.Combine(root,"test.ini")){ToolsFolder=Path.GetFullPath("outputs/FreedomSnapRec/tools"),OutputFolder=root,CaptureTarget="GameWindow",CaptureWindowClientOnly=true,CaptureWindowHandle=target.Handle.ToInt64(),CaptureWindowProcessId=pid,EncodingMode="Direct",Codec="H264",H264SoftwareEncoder="x264",DirectEncoder="CPU",H264Hdr=false,Container="mp4",Fps=30,FixedFps=true,Quality=60,SystemAudio=false,Microphone=false,Webcam=false,Cursor=false,TextOverlayEnabled=false,DrawingEnabled=false,FpsDisplayMode=1,FpsShowSuffix=false};
            s.Mode="화면만";ToolPaths.Configure(s);using var connection=D3D12HookConnection.Open(s);s.Area=D3D12GameSource.Prepare(s);using var publisher=new GameFpsPublisher(target.Handle,pid);
            using var recording=new DirectRecordingSession(s,()=>new D3D12GameSource(s));var completed=new TaskCompletionSource<(bool,string)>();recording.Completed+=(ok,message)=>completed.TrySetResult((ok,message));
            using var meter=new FpsOverlayMeter();recording.Start();var clock=Stopwatch.StartNew();
            try{while(clock.ElapsedMilliseconds<8000&&!completed.Task.IsCompleted){meter.Update(recording.Frames,recording.Elapsed.TotalSeconds);publisher.Publish(Settings.DefaultFpsOverlay with{Text=FpsOverlayMeter.Format(meter.Value,false)});Application.DoEvents();Thread.Sleep(25);}}
            finally{recording.Stop();}
            clock.Restart();while(!completed.Task.IsCompleted&&clock.ElapsedMilliseconds<30000){Application.DoEvents();Thread.Sleep(20);}
            result["recordingCompleted"]=completed.Task.IsCompleted;result["recordingSucceeded"]=completed.Task.IsCompleted&&completed.Task.Result.Item1;result["recordingMessage"]=completed.Task.IsCompleted?completed.Task.Result.Item2:"Timeout";
            result["nativeStatus"]=publisher.Status;result["nativeError"]=publisher.Error;result["nativeDrawn"]=publisher.Drawn;result["swapEffect"]=publisher.OutputEffect;result["exclusiveFullscreen"]=publisher.Fullscreen;result["recordedFrames"]=recording.Frames;result["recordedFps"]=meter.Value;result["width"]=s.Area.Width;result["height"]=s.Area.Height;result["processAlive"]=!Process.GetProcessById(pid).HasExited;
            bool passed=publisher.Status==1&&publisher.Drawn>10&&recording.Frames>1&&completed.Task.IsCompleted&&completed.Task.Result.Item1;result["passed"]=passed;if(!passed)Environment.ExitCode=1;
        }catch(Exception e){result["passed"]=false;result["error"]=e.ToString();Environment.ExitCode=1;}
        File.WriteAllText(Path.Combine(root,"results.json"),JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
    }
}
