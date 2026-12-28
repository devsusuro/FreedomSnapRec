using System.Text.Json;
namespace FreedomSnapRec;
// Never encodes. The tool fixtures are text files, so an unguarded path fails with a different error
// instead of opening the AMD encoder at a size that can hang the driver.
internal static class AmdHevcSizeTests
{
    const System.Reflection.BindingFlags Flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    sealed class Frames:DirectRecordingSession.IFrameSource
    {
        public int Read(byte[] pixels)=>1;
        public void MoveTo(Point point){}public void Dispose(){}
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        string tools=Path.Combine(directory,"tool-fixture");Directory.CreateDirectory(tools);
        foreach(string name in new[]{"ffmpeg.exe","ffprobe.exe"})File.WriteAllText(Path.Combine(tools,name),"fixture");
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"amd-hevc-size-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name,int width=128,int height=128)=>new(Path.Combine(directory,name+".ini")){ToolsFolder=tools,OutputFolder=directory,EncodingMode="Direct",DirectEncoder="AMD",Codec="HEVC",Container="mkv",CaptureTarget="Rectangle",Mode="화면만",Area=new Rectangle(0,0,width,height),StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        void Blocked(Settings s,Action action)
        {
            string expected=L.T("hevc.amdSize",s.Area.Width,s.Area.Height,AmdHevcSize.MinWidth,AmdHevcSize.MinHeight);
            try{action();}catch(Exception e)when(e.GetBaseException() is InvalidOperationException error&&error.Message==expected){return;}
            throw new Exception("Unsafe size was not blocked");
        }
        Check("Boundary uses the padded size",()=>
        {
            foreach(var (width,height,small) in new[]{(128,128,true),(254,128,true),(256,126,true),(255,127,false),(256,128,false),(320,240,false),(1920,64,true)})
                if(AmdHevcSize.TooSmall(new Size(width,height))!=small)throw new Exception($"{width}x{height}");
        });
        Check("Other codecs and encoders are unaffected",()=>
        {
            foreach(var (encoder,codec) in new[]{("NVIDIA","HEVC"),("CPU","HEVC"),("Intel","HEVC"),("AMD","H264"),("AMD","AV1")}){var s=Config("other");s.DirectEncoder=encoder;s.Codec=codec;AmdHevcSize.Check(s);}
        });
        Check("Background, explicit and format checks stop before the encoder",()=>
        {
            var s=Config("probe");Blocked(s,()=>DirectEncoderOptions.Check(s).GetAwaiter().GetResult());
            Blocked(s,()=>H265Inspection.Inspect(s).GetAwaiter().GetResult());
            foreach(string mode in new[]{"Fixed","Range"})
            {
                var preflight=Config("preflight");preflight.QpMode=mode;int count=0;var cache=new EncoderPreflight(x=>{count++;return Task.CompletedTask;});
                Blocked(preflight,()=>cache.Resolve(preflight).GetAwaiter().GetResult());
                if(count!=0||!AmdQpRange.Available(preflight))throw new Exception("Encoder check ran or range was disabled");
            }
        });
        Check("SDR and HDR recording stop before the encoder",()=>
        {
            var sdr=Config("sdr");using(var session=new DirectRecordingSession(sdr,()=>new Frames()))Blocked(sdr,session.Start);
            var hdr=Config("hdr");hdr.H265Hdr=true;hdr.CaptureApi="WindowsGraphicsCapture";
            if(!HdrRecordingOptions.Enabled(hdr))throw new Exception("HDR fixture");
            Blocked(hdr,()=>HdrRecordingOptions.Arguments(hdr,Path.Combine(directory,"unused.mkv")));
            using(var session=new DirectRecordingSession(hdr,()=>new Frames(),validateHdrMonitor:false))Blocked(hdr,session.Start);
            hdr.Area=new Rectangle(0,0,256,128);HdrRecordingOptions.Arguments(hdr,Path.Combine(directory,"unused.mkv"));
        });
        Check("Automatic encoding avoids hardware only when an AMD GPU may be selected",()=>
        {
            var amd=new GpuInventory.Result([new("NVIDIA",0x10de),new("AMD",0x1002)],0,null);
            var nvidia=new GpuInventory.Result([new("NVIDIA",0x10de)],0,null);
            var s=Config("automatic");s.EncodingMode="Automatic";s.Hardware=true;
            if(!AmdHevcSize.AvoidAutomaticHardware(s,amd)||AmdHevcSize.AvoidAutomaticHardware(s,nvidia)||!AmdHevcSize.AvoidAutomaticHardware(s,new([],0,"failed")))throw new Exception("GPU rule");
            s.Codec="H264";if(AmdHevcSize.AvoidAutomaticHardware(s,amd))throw new Exception("H264 changed");
            s.Codec="HEVC";s.Area=new Rectangle(0,0,256,128);if(AmdHevcSize.AvoidAutomaticHardware(s,amd))throw new Exception("Supported size changed");
        });
        Check("Advanced options use the recorded target instead of a leftover rectangle",()=>
        {
            var screen=Screen.PrimaryScreen!;var small=new Rectangle(100,100,128,128);var neutral=new Size(1280,720);
            using var window=new Form{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(20,20),Size=new Size(501,401)};window.Show();
            if(!WindowCapture.TryTargetBounds(window.Handle,false,out var windowBounds))throw new Exception("Window fixture");
            void Expect(string target,Size expected,Action<Settings>? change=null)
            {
                var s=Config("advanced-"+target);s.CaptureTarget=target;s.RectangleArea=small;s.Area=small;change?.Invoke(s);
                using var main=new MainForm(s,preview:true);var area=(AreaForm)typeof(MainForm).GetField("area",Flags)!.GetValue(main)!;area.SetArea(small);
                s.CaptureTarget=target;change?.Invoke(s);var actual=main.AdvancedEncodingSettings();
                if(actual.CaptureTarget!=target||actual.Area.Size!=expected)throw new Exception($"{target}: {actual.Area.Size}, expected {expected}");
                if(target=="Rectangle")Blocked(actual,()=>AmdHevcSize.Check(actual));else AmdHevcSize.Check(actual);
            }
            Expect("Rectangle",small.Size);
            Expect("Display",screen.Bounds.Size,s=>s.CaptureDisplay=screen.DeviceName);
            Expect("Display",neutral,s=>s.CaptureDisplay="missing");
            Expect("Window",WindowCapture.RecordingBounds(windowBounds).Size,s=>{s.CaptureWindowHandle=window.Handle.ToInt64();s.CaptureWindowProcessId=WindowCapture.ProcessId(window.Handle);});
            Expect("Window",neutral);
            Expect("GameWindow",neutral);
        });
        Check("Messages exist in both languages",()=>
        {
            foreach(string language in new[]{"en-US","ko-KR"}){L.Load(language);if(!L.T("hevc.amdSize",128,130,256,128).Contains("128×130")||!L.T("hevc.amdAutomaticSize",256,128).Contains("256×128"))throw new Exception(language);}
        });
    }
}