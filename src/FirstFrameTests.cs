using System.Diagnostics;
using System.Text.Json;

namespace FreedomSnapRec;
internal sealed class FirstFrameTests : Form
{
    internal FirstFrameTests(string directory)
    {
        Directory.CreateDirectory(directory);AutoScaleMode=AutoScaleMode.None;ClientSize=new Size(320,240);StartPosition=FormStartPosition.Manual;Location=Screen.PrimaryScreen!.Bounds.Location+new Size(120,150);TopMost=true;Text="First frame verification";
        Shown+=async(s,e)=>
        {
            var results=new List<object>();
            foreach(var test in new[]{("dd-static-1","DesktopDuplication",false,false,false),("dd-static-2","DesktopDuplication",false,false,false),("dd-cursor","DesktopDuplication",true,false,false),("dd-black","DesktopDuplication",false,true,false),("wgc-static","WindowsGraphicsCapture",false,false,false),("dd-live-audio","DesktopDuplication",false,false,true)})
            {
                try
                {
                    BackColor=test.Item4?Color.Black:Color.FromArgb(210,120,65);Refresh();await Task.Delay(200);
                    string folder=Path.Combine(directory,test.Item1);
                    var settings=new Settings(Path.Combine(directory,test.Item1+".ini")){OutputFolder=folder,Area=new Rectangle(PointToScreen(Point.Empty),ClientSize),EncodingMode="Direct",DirectEncoder="CPU",Codec="H264",Mode=test.Item5?"화면+소리":"화면만",AudioCompressionTiming="During",CaptureApi=test.Item2,Cursor=test.Item3,Fps=60,FixedFps=true,Container="mp4"};
                    using var session=new DirectRecordingSession(settings);var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));
                    session.Start();await Task.Delay(850);session.Stop();var outcome=await done.Task.WaitAsync(TimeSpan.FromSeconds(25));if(!outcome.Item1)throw new Exception(outcome.Item2);
                    string file=Directory.GetFiles(folder,"*.mp4").Single();string first=Path.Combine(directory,test.Item1+"-first.png");
                    var decoded=await RecordingSession.RunFfmpeg(new[]{"-v","error","-nostdin","-n","-i",file,"-frames:v","1",first},15);if(decoded.Code!=0)throw new Exception(decoded.Log);
                    using var image=new Bitmap(first);var center=image.GetPixel(image.Width/2,image.Height/2);
                    if(test.Item4?(center.R>5||center.G>5||center.B>5):(center.R<160||center.G<70||center.B<20))throw new Exception("Unexpected first frame "+center);
                    var probe=await RecordingRecovery.Run(Path.Combine(AppContext.BaseDirectory,"tools","ffprobe.exe"),new[]{"-v","error","-show_entries","stream=codec_type,start_time,duration","-of","json",file},CancellationToken.None);if(probe.Code!=0)throw new Exception(probe.Error);
                    using var json=JsonDocument.Parse(probe.Output);var streams=json.RootElement.GetProperty("streams").EnumerateArray().ToArray();
                    double Number(JsonElement stream,string name)=>double.Parse(stream.GetProperty(name).GetString()!,System.Globalization.CultureInfo.InvariantCulture);
                    var video=streams.Single(x=>x.GetProperty("codec_type").GetString()=="video");if(Math.Abs(Number(video,"start_time"))>.002)throw new Exception("Video starts after zero");
                    if(test.Item5){var audio=streams.Single(x=>x.GetProperty("codec_type").GetString()=="audio");if(Math.Abs(Number(audio,"start_time")-Number(video,"start_time"))>.06||Math.Abs(Number(audio,"duration")-Number(video,"duration"))>.12)throw new Exception("A/V alignment");}
                    results.Add(new{name=test.Item1,passed=true,file,firstFrameRgb=$"{center.R},{center.G},{center.B}",elapsed=session.Elapsed.TotalSeconds});
                }
                catch(Exception error){results.Add(new{name=test.Item1,passed=false,error=error.ToString()});}
                File.WriteAllText(Path.Combine(directory,"first-frame-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
            }
            Close();
        };
    }
}
