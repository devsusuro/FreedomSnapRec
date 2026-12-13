using System.Runtime.InteropServices;
using System.Text;
namespace FreedomSnapRec;
public sealed partial class MainForm
{
    IntPtr recordingGameWindow;int recordingGamePid;string recordingGameTitle="";
    [DllImport("user32.dll",EntryPoint="GetWindowTextW",CharSet=CharSet.Unicode)]static extern int ReadRecordingWindowTitle(IntPtr window,StringBuilder text,int capacity);
    void RememberRecordingTarget()
    {
        bool game=settings.CaptureTarget=="GameWindow";
        recordingGameWindow=game?new IntPtr(settings.CaptureWindowHandle):IntPtr.Zero;recordingGamePid=game?settings.CaptureWindowProcessId:0;recordingGameTitle=game?settings.CaptureWindowTitle:"";
    }
    internal string RecordingStatusLine(string message)
    {
        string line=message.ReplaceLineEndings("\n").Split('\n').FirstOrDefault(s=>!string.IsNullOrWhiteSpace(s))??L.T("ui.002");
        if(session?.Active!=true||recordingGameWindow==IntPtr.Zero)return line;
        if(WindowCapture.OwnedBy(recordingGameWindow,recordingGamePid)){
            var title=new StringBuilder(2048);if(ReadRecordingWindowTitle(recordingGameWindow,title,title.Capacity)>0)recordingGameTitle=title.ToString().ReplaceLineEndings(" ").Trim();
        }
        return string.IsNullOrWhiteSpace(recordingGameTitle)?line:line+" / "+recordingGameTitle;
    }
}
