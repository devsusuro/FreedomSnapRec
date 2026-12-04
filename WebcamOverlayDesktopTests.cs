using System.Text.Json;
namespace FreedomSnapRec;
internal sealed class WebcamOverlayDesktopTests:Form
{
    internal WebcamOverlayDesktopTests(string root)
    {
        Directory.CreateDirectory(root);ClientSize=new Size(440,320);BackColor=Color.FromArgb(30,80,180);Location=new Point(80,100);StartPosition=FormStartPosition.Manual;Text="Webcam overlay desktop verification";
        Shown+=async(_,_)=>
        {
            var results=new List<object>();await Task.Delay(200);
            foreach(string api in new[]{"WindowsGraphicsCapture","DesktopDuplication"})
            {
                try
                {
                    string dir=Path.Combine(root,api);Directory.CreateDirectory(dir);var s=new Settings(Path.Combine(dir,"test.ini")){OutputFolder=dir,Area=new Rectangle(PointToScreen(Point.Empty),ClientSize),Mode="화면만",SystemAudio=false,Microphone=false,Webcam=true,WebcamSaveMode="Overlay",EncodingMode="Direct",DirectEncoder="CPU",Codec="H264",Container="mp4",Fps=30,FixedFps=true,CaptureApi=api,WebcamSize=50,WebcamHeightSize=50};
                    using var session=new DirectRecordingSession(s);var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();await Task.Delay(900);session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(40));if(!result.Item1)throw new Exception(result.Item2);
                    string file=Directory.GetFiles(dir,"*.mp4").Single(),first=Path.Combine(dir,"first.bgra");var decode=await RecordingSession.RunFfmpeg(["-v","error","-i",file,"-frames:v","1","-pix_fmt","bgra","-f","rawvideo",first],20);if(decode.Code!=0)throw new Exception(decode.Log);var bytes=File.ReadAllBytes(first);int i=(20*440+20)*4;if(Math.Abs(bytes[i]-180)>15||Math.Abs(bytes[i+1]-80)>15||Math.Abs(bytes[i+2]-30)>15)throw new Exception("Unexpected first screen frame color");results.Add(new{api,passed=true,file});
                }
                catch(Exception e){results.Add(new{api,passed=false,error=e.ToString()});}
                File.WriteAllText(Path.Combine(root,"desktop-overlay-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
            }
            Close();
        };
    }
}
