using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class GameConnectionDiagnostics
{
    internal static object? Snapshot(int pid)
    {
        try
        {
            using var map=MemoryMappedFile.OpenExisting($"Local\\SnapRec.DxgiDiagnostic.{pid}",MemoryMappedFileRights.Read);
            using var view=map.CreateViewAccessor(0,128,MemoryMappedFileAccess.Read);
            if(view.ReadInt64(0)!=0x4447584931)return null;
            ulong size=(ulong)view.ReadInt64(16);
            return new{stage=view.ReadInt64(8),width=(uint)size,height=(uint)(size>>32),format=view.ReadInt64(24),hr=$"0x{unchecked((uint)view.ReadInt64(32)):X8}",presents=view.ReadInt64(40),matches=view.ReadInt64(48),published=view.ReadInt64(56),sourceWindow=$"0x{view.ReadInt64(64):X}",requestedWindow=$"0x{view.ReadInt64(72):X}",flags=view.ReadInt64(80)};
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException){return null;}
    }
    internal static long? DirectDrawPublished(int pid)
    {
        try{using var map=MemoryMappedFile.OpenExisting($"Local\\SnapRec.DirectDrawDiagnostic.{pid}",MemoryMappedFileRights.Read);using var view=map.CreateViewAccessor(0,32,MemoryMappedFileAccess.Read);return view.ReadInt64(0)==0x4444525731?view.ReadInt64(24):null;}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException){return null;}
    }
    internal static bool DirectDrawReadyWithoutFrames(int pid)
    {
        try
        {
            using var map=MemoryMappedFile.OpenExisting($"Local\\SnapRec.DirectDrawDiagnostic.{pid}",MemoryMappedFileRights.Read);
            using var view=map.CreateViewAccessor(0,40,MemoryMappedFileAccess.Read);
            return view.ReadInt64(0)==0x4444525731&&view.ReadInt64(32) is 2 or 3 or 12&&view.ReadInt64(16)==0&&view.ReadInt64(24)==0;
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException){return false;}
    }
    internal static Rectangle? ReadDirectDrawRegion(int pid,IntPtr window,Rectangle client)
    {
        const int sequenceOffset=352, regionEnd=440;
        try
        {
            using var map=MemoryMappedFile.OpenExisting($"Local\\SnapRec.DirectDrawDiagnostic.{pid}",MemoryMappedFileRights.Read);
            using var view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read);
            if(view.Capacity<regionEnd||view.ReadInt64(0)!=0x4444525731)return null;
            long sequence=view.ReadInt64(sequenceOffset);
            if(sequence<=0||(sequence&1)!=0||view.ReadUInt64(360)!=unchecked((ulong)window.ToInt64()))return null;
            long tick=view.ReadInt64(368);
            long age=Environment.TickCount64-tick;
            if(tick<=0||age is <0 or >10000||
                view.ReadInt64(376)!=client.Left||view.ReadInt64(384)!=client.Top||
                view.ReadInt64(392)!=client.Right||view.ReadInt64(400)!=client.Bottom)return null;
            long left=view.ReadInt64(408),top=view.ReadInt64(416),right=view.ReadInt64(424),bottom=view.ReadInt64(432);
            Thread.MemoryBarrier();
            if(view.ReadInt64(sequenceOffset)!=sequence||
                left<client.Left||top<client.Top||right>client.Right||bottom>client.Bottom||right<=left||bottom<=top)return null;
            return Rectangle.FromLTRB((int)left,(int)top,(int)right,(int)bottom);
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException){return null;}
    }
    internal static object? DirectDrawSnapshot(int pid)
    {
        try{using var map=MemoryMappedFile.OpenExisting($"Local\\SnapRec.DirectDrawDiagnostic.{pid}",MemoryMappedFileRights.Read);using var view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read);
            if(view.ReadInt64(0)!=0x4444525731)return null;
            long stage=view.ReadInt64(32);string reason=stage switch{1=>"install",2=>"prepared hooks ready",3=>"fallback hooks ready",4=>"hook install failed",11=>"surface interface unavailable",12=>"no matching requested window",20=>"capture entered",21=>"no surface/window",22=>"window minimized",23=>"surface description failed",24=>"crop outside surface",25=>"unsupported dimensions",26=>"size changed",27=>"frame channel allocation failed",28=>"surface lock failed",29=>"unsupported pixel format/pitch",30=>"palette unavailable",40=>"frame published",41=>"frame publication skipped",_=>"unknown"};
            return new{callbacks=view.ReadInt64(8),captures=view.ReadInt64(16),published=view.ReadInt64(24),stage,reason,hr=$"0x{unchecked((uint)view.ReadInt64(40)):X8}",caps=$"0x{view.ReadInt64(48):X}",pixelFlags=$"0x{view.ReadInt64(56):X}",fourCC=$"0x{view.ReadInt64(64):X8}",bits=view.ReadInt64(72),width=view.ReadInt64(80),height=view.ReadInt64(88),blts=view.ReadInt64(96),flips=view.ReadInt64(104),unlocks=view.ReadInt64(112),other=view.ReadInt64(120),region=view.Capacity>=192?new{left=view.ReadInt64(128),top=view.ReadInt64(136),right=view.ReadInt64(144),bottom=view.ReadInt64(152),clientWidth=view.ReadInt64(160),clientHeight=view.ReadInt64(168),originX=view.ReadInt64(176),originY=view.ReadInt64(184)}:null};
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException){return null;}
    }
    internal static string Describe(int pid)=>(Snapshot(pid) is object value?"\nDXGI: "+JsonSerializer.Serialize(value):"")+(DirectDrawSnapshot(pid) is object draw?"\nDirectDraw: "+JsonSerializer.Serialize(draw):"")+(GamePublicationTrace.Read(pid) is {Length:>0} trace?"\nPublication: "+JsonSerializer.Serialize(trace.TakeLast(4)):"");
    internal static void Check(int pid,string root,bool record=false,int sampleMilliseconds=1000)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var result=new Dictionary<string,object?>();
        try
        {
            using var process=Process.GetProcessById(pid);var window=WindowCapture.Describe(process.MainWindowHandle)??throw new IOException("Target window unavailable");
            var settings=new Settings(Path.Combine(root,"probe.ini")){CaptureTarget="GameWindow",CaptureWindowClientOnly=true,CaptureWindowHandle=window.Handle.ToInt64(),CaptureWindowProcessId=pid,EncodingMode="Direct",Codec="H264",DirectEncoder="CPU",H264SoftwareEncoder="x264",H264Hdr=false,Cursor=false,SystemAudio=false,Microphone=false,Webcam=false,TextOverlayEnabled=false,DrawingEnabled=false,FpsDisplayMode=0,Mode="화면만",OutputFolder=root,ToolsFolder=Path.Combine(AppContext.BaseDirectory,"tools"),Fps=20,FixedFps=true};
            int frames=0;
            using(var connection=D3D12HookConnection.Open(settings))
            {
                settings.Area=D3D12GameSource.Prepare(settings);using var source=new D3D12GameSource(settings,settings.Area.Size);var pixels=new byte[settings.Area.Width*settings.Area.Height*4];var timer=Stopwatch.StartNew();
                while(timer.ElapsedMilliseconds<sampleMilliseconds){frames+=source.Read(pixels);Thread.Sleep(10);}
                result["connectedDiagnostic"]=Snapshot(pid);
            }
            result["frames"]=frames;result["passed"]=frames>0;result["size"]=settings.Area.Size.ToString();
            if(record&&frames>0)
            {
                using var recording=new DirectRecordingSession(settings);var completed=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);recording.Completed+=(ok,message)=>completed.TrySetResult((ok,message));
                recording.Start();Thread.Sleep(2000);recording.Stop();var outcome=completed.Task.WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
                result["recordedFrames"]=recording.Frames;result["recordingPassed"]=outcome.Item1;result["recordingMessage"]=outcome.Item2;
                result["passed"]=frames>0&&recording.Frames>0&&outcome.Item1;if(!(bool)result["passed"]!)Environment.ExitCode=1;
            }
        }
        catch(Exception error){result["passed"]=false;result["error"]=error.ToString();Environment.ExitCode=1;}
        finally{result["diagnostic"]=Snapshot(pid);File.WriteAllText(Path.Combine(root,"connection.json"),JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));}
    }
}
