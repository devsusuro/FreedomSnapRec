using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Text.Json;

namespace FreedomSnapRec;
internal static class DxgiOverlayTests
{
    static void Require(bool value,string message){if(!value)throw new IOException(message);}
    internal static void LegacyFrames(string root)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        foreach(var test in new[]{("x64","9"),("x86","9"),("x64","9Ex"),("x86","9Ex"),("x86","8")})
        {
            Process? process=null;
            try
            {
                var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,$"LegacyCaptureSample.{test.Item1}.exe")){UseShellExecute=false};info.Environment["SNAPREC_LEGACY_API"]=test.Item2;process=Process.Start(info)!;
                CaptureWindow? window=null;var timer=Stopwatch.StartNew();
                while(window is null&&timer.ElapsedMilliseconds<6000){Require(!process.HasExited,"Fixture exited");process.Refresh();if(process.MainWindowHandle!=IntPtr.Zero)window=WindowCapture.Describe(process.MainWindowHandle);Thread.Sleep(20);}
                Require(window is not null,"Fixture window missing");
                var s=new Settings(Path.Combine(root,test.Item1+test.Item2+".ini")){CaptureTarget="GameWindow",CaptureWindowClientOnly=true,CaptureWindowHandle=window!.Handle.ToInt64(),CaptureWindowProcessId=process.Id,EncodingMode="Direct",Codec="H264",DirectEncoder="CPU",H264Hdr=false};
                int frames=0;for(int i=0;i<2;i++){using var connection=D3D12HookConnection.Open(s);s.Area=D3D12GameSource.Prepare(s);using var source=new D3D12GameSource(s);var pixels=new byte[s.Area.Width*s.Area.Height*4];timer.Restart();while(timer.ElapsedMilliseconds<200){frames+=source.Read(pixels);Thread.Sleep(10);}}
                Require(frames>0&&!process.HasExited,"No frames or target exited");results.Add(new{architecture=test.Item1,api=test.Item2,passed=true,frames});
            }
            catch(Exception error){results.Add(new{architecture=test.Item1,api=test.Item2,passed=false,error=error.ToString()});Environment.ExitCode=1;}
            finally{if(process is not null){if(!process.HasExited){process.CloseMainWindow();if(!process.WaitForExit(2000)){process.Kill();process.WaitForExit(2000);}}process.Dispose();}}
            File.WriteAllText(Path.Combine(root,"results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        }
    }
    internal static void Run(string root,bool baseline,bool tenbit=false)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        foreach(string architecture in new[]{"x64","x86"})foreach(string api in new[]{"11","10.1","10"})
        {
            Process? process=null;
            try
            {
                var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,$"DxgiOverlaySample.{architecture}.exe")){UseShellExecute=false};
                info.Environment["SNAPREC_LEGACY_API"]=api;if(tenbit)info.Environment["SNAPREC_LEGACY_TENBIT"]="1";process=Process.Start(info)!;
                MemoryMappedFile? map=null;var timer=Stopwatch.StartNew();
                while(map is null&&timer.ElapsedMilliseconds<6000)
                {
                    Require(!process.HasExited,"Fixture exited before publishing its state");
                    try{map=MemoryMappedFile.OpenExisting($"Local\\SnapRec.OverlayFixture.{process.Id}");}catch(FileNotFoundException){Thread.Sleep(20);}
                }
                Require(map is not null,"Fixture map missing");using var opened=map!;using var view=opened.CreateViewAccessor(0,48,MemoryMappedFileAccess.Read);
                var window=new IntPtr(view.ReadInt64(8));while(!WindowCapture.TryClientBounds(window,out _)&&timer.ElapsedMilliseconds<6000)Thread.Sleep(10);
                var settings=new Settings(Path.Combine(root,$"{architecture}-{api}.ini")){CaptureTarget="GameWindow",CaptureWindowClientOnly=true,CaptureWindowHandle=window.ToInt64(),CaptureWindowProcessId=process.Id,EncodingMode="Direct",DirectEncoder="CPU",Codec="H264",H264SoftwareEncoder="x264",H264Hdr=false};
                int reads=0;
                // Repeat connection/release to cover auto-detection followed by recording.
                for(int cycle=0;cycle<(baseline?1:3);cycle++)
                {
                    using(var connection=D3D12HookConnection.Open(settings))
                    {
                        settings.Area=D3D12GameSource.Prepare(settings);using var source=new D3D12GameSource(settings);var pixels=new byte[settings.Area.Width*settings.Area.Height*4];
                        var until=Stopwatch.StartNew();while(until.ElapsedMilliseconds<250){if(source.Read(pixels)>0){reads++;if(tenbit)Require(Math.Abs(pixels[0]-230)<=1&&Math.Abs(pixels[1]-38)<=1&&Math.Abs(pixels[2]-25)<=1&&pixels[3]==255,"RGB10 to BGRA8 channel/quantization mismatch");}Thread.Sleep(10);}
                    }
                    Thread.Sleep(60);
                }
                long frames=view.ReadInt64(16),calls=view.ReadInt64(24),cycles=view.ReadInt64(32);int changed=view.ReadInt32(40);
                if(baseline)Require(changed!=0&&cycles>0,"Old hook did not reproduce the overlay callback cycle");
                else Require(changed==0&&cycles==0&&reads>0&&calls>0&&!process.HasExited,"Overlay recursion/table change/no frames");
                results.Add(new{architecture,api,baseline,tenbit,passed=true,frames,calls,cycles,changed,reads,diagnostic=GameConnectionDiagnostics.Snapshot(process.Id)});
            }
            catch(Exception error){results.Add(new{architecture,api,baseline,passed=false,error=error.ToString()});Environment.ExitCode=1;}
            finally{if(process is not null){if(!process.HasExited){process.CloseMainWindow();if(!process.WaitForExit(2000)){process.Kill();process.WaitForExit(2000);}}process.Dispose();}}
            File.WriteAllText(Path.Combine(root,"results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        }
    }
}
