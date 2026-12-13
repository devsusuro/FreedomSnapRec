using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class StartupBenchmarks
{
    internal static Action<string>? Probe;
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,int message,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int command);
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    internal static void Run(string directory,string mode)
    {
        Directory.CreateDirectory(directory);var clock=Stopwatch.StartNew();var marks=new List<object>();void Mark(string name)=>marks.Add(new{name,ms=clock.Elapsed.TotalMilliseconds});Probe=Mark;
        var s=new Settings(Path.Combine(directory,"benchmark.ini")){OutputFolder=directory,ToolsFolder=Path.GetFullPath("outputs/FreedomSnapRec/tools"),StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",ActiveWindowScreenshotKey="",DrawingToggleKey="",WebcamPreviewKey="",MousePreviewKey="",DrawingEnabled=false,Webcam=false,TextOverlayEnabled=false,MouseShowEffects=false,StartMinimized=false};L.Load(s.Language);Mark("language-ready");
        using var main=new MainForm(s,preview:mode!="main");Mark("main-constructor-complete");
        if(mode=="main")
        {
            bool painted=false,done=false;var record=(Button)typeof(MainForm).GetField("record",F)!.GetValue(main)!;record.Paint+=(_,_)=>painted=true;main.Shown+=(_,_)=>{Mark("main-shown");ShowWindow(main.Handle,5);main.Refresh();};
            EventHandler? idle=null;idle=(_,_)=>
            {
                if(!painted||done)return;done=true;Application.Idle-=idle;Mark("main-first-idle-click-ready");
                File.WriteAllText(Path.Combine(directory,"startup-main.json"),JsonSerializer.Serialize(new{processAgeMs=(DateTime.UtcNow-Process.GetCurrentProcess().StartTime.ToUniversalTime()).TotalMilliseconds,marks},new JsonSerializerOptions{WriteIndented=true}));main.BeginInvoke(new Action(main.Close));
            };
            Application.Idle+=idle;try{Application.Run(main);}finally{Application.Idle-=idle;Probe=null;}return;
        }
        var results=new List<object>();main.Show();Application.DoEvents();
        try
        {
            foreach(var screen in Screen.AllScreens)
            {
                var oldCursor=Cursor.Position;Cursor.Position=screen.Bounds.Location+new Size(100,100);Application.DoEvents();clock.Restart();marks.Clear();bool accepted=false;double paintMs=0,clickMs=0;
                main.RegionStartupProbe=Mark;main.RegionPickerCreated=picker=>
                {
                    bool posted=false;picker.Paint+=(_,_)=>{if(posted)return;posted=true;paintMs=clock.Elapsed.TotalMilliseconds;Mark("first-paint-complete");PostMessage(picker.Handle,0x201,(IntPtr)1,(IntPtr)((100&65535)|(100<<16)));};
                    picker.MouseDown+=(_,_)=>picker.BeginInvoke(new Action(()=>{accepted=!picker.Selection.IsEmpty;clickMs=clock.Elapsed.TotalMilliseconds;Mark("first-click-accepted");picker.HandleKey(Keys.Escape);}));
                };
                typeof(MainForm).GetMethod("RequestIndependentScreenshot",F)!.Invoke(main,[false]);long until=Environment.TickCount64+12000;while(main.ScreenshotTask?.IsCompleted!=true&&Environment.TickCount64<until){Application.DoEvents();Thread.Sleep(1);}if(main.ScreenshotTask?.IsCompleted!=true||!accepted)throw new Exception("First click did not select an anchor");
                results.Add(new{screen=screen.DeviceName,width=screen.Bounds.Width,height=screen.Bounds.Height,firstPaintMs=paintMs,firstAcceptedClickMs=clickMs,accepted,marks=marks.ToArray()});Cursor.Position=oldCursor;
            }
            File.WriteAllText(Path.Combine(directory,"startup-region.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        }
        finally{Probe=null;main.Close();}
    }
}
