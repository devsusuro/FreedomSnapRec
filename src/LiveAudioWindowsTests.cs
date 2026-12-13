using System.Text.Json;
namespace FreedomSnapRec;
internal sealed class LiveAudioWindowsTests : Form
{
    internal LiveAudioWindowsTests(string directory)
    {
        Directory.CreateDirectory(directory);ClientSize=new Size(320,240);StartPosition=FormStartPosition.Manual;Location=new Point(100,100);Text="Audio compression verification";BackColor=Color.SteelBlue;
        Shown+=async(s,e)=>
        {
            var results=new List<object>();
            foreach(string timing in new[]{"After","During"})
            {
                try
                {
                    var settings=new Settings(Path.Combine(directory,timing+".ini")){OutputFolder=Path.Combine(directory,timing),Area=new Rectangle(PointToScreen(Point.Empty),ClientSize),AudioCompressionTiming=timing,CaptureApi="WindowsGraphicsCapture",Mode="화면+소리",Container="mp4",Codec="H264",Fps=30,FixedFps=true};
                    await LiveAudioTests.WindowsVideo(settings);results.Add(new{timing,passed=true});
                }
                catch(Exception error){results.Add(new{timing,passed=false,error=error.ToString()});}
                File.WriteAllText(Path.Combine(directory,"live-audio-windows-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
            }
            Close();
        };
    }
}
