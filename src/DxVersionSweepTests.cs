using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class DxVersionSweepTests
{
    static void Require(bool ok,string message){if(!ok)throw new IOException(message);}
    internal static void Legacy(string root,bool baseline,bool formatSweep)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        foreach(string arch in new[]{"x64","x86"})foreach(string api in new[]{"8","9","9ex"})
        foreach(int format in formatSweep?new[]{21,22,23,24,25,31,32,33,35}:new[]{22})
        {
            if(arch=="x64"&&api=="8")continue;Process? process=null;
            try
            {
                var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,$"LegacyOverlaySample.{arch}.exe")){UseShellExecute=false};
                info.Environment["SNAPREC_LEGACY_API"]=api;info.Environment["SNAPREC_BACKBUFFER_FORMAT"]=format.ToString();if(!formatSweep)info.Environment["SNAPREC_TEST_OVERLAY"]="1";
                process=Process.Start(info)!;MemoryMappedFile? map=null;var timer=Stopwatch.StartNew();
                while(map is null&&timer.ElapsedMilliseconds<8000){Require(!process.HasExited,"Fixture exited before state");try{map=MemoryMappedFile.OpenExisting($"Local\\SnapRec.LegacyFixture.{process.Id}");}catch(FileNotFoundException){Thread.Sleep(10);}}
                Require(map is not null,"Legacy fixture map missing");using var opened=map!;using var view=opened.CreateViewAccessor(0,72,MemoryMappedFileAccess.Read);
                while(view.ReadInt32(16)==0&&timer.ElapsedMilliseconds<8000&&!process.HasExited)Thread.Sleep(10);
                if(view.ReadInt32(16)<0){Require(formatSweep,"Default device unavailable");results.Add(new{arch,api,format,passed=true,status="device-format-unavailable",hr=$"0x{unchecked((uint)view.ReadInt32(28)):X8}"});continue;}
                Require(view.ReadInt32(16)==1,"Fixture failed to initialize");int actualApi=view.ReadInt32(20),actualFormat=view.ReadInt32(24);
                Require(actualApi==(api=="8"?8:api=="9ex"?91:9),"Wrong DirectX API created");
                var window=new IntPtr(view.ReadInt64(8));while(!WindowCapture.TryClientBounds(window,out _)&&timer.ElapsedMilliseconds<8000)Thread.Sleep(10);
                var s=new Settings(Path.Combine(root,$"{arch}-{api}-{format}.ini")){CaptureTarget="GameWindow",CaptureWindowClientOnly=true,CaptureWindowHandle=window.ToInt64(),CaptureWindowProcessId=process.Id,Codec="H264",DirectEncoder="CPU",EncodingMode="Direct"};
                int reads=0;string? connectionError=null;
                try
                {
                    for(int cycle=0;cycle<(baseline?1:2);cycle++)
                    {
                        using var connection=D3D12HookConnection.Open(s);s.Area=D3D12GameSource.Prepare(s);using var source=new D3D12GameSource(s);var pixels=new byte[s.Area.Width*s.Area.Height*4];timer.Restart();
                        while(timer.ElapsedMilliseconds<220){if(source.Read(pixels)>0){reads++;int tolerance=actualFormat is 23 or 24 or 25?8:1;Require(Math.Abs(pixels[0]-230)<=tolerance&&Math.Abs(pixels[1]-38)<=tolerance&&Math.Abs(pixels[2]-26)<=tolerance&&pixels[3]==255,"Legacy pixel channels/precision mismatch");}Thread.Sleep(10);}
                    }
                }
                catch(Exception error){connectionError=error.ToString();if(!baseline)throw;}
                long calls=view.ReadInt64(40),cycles=view.ReadInt64(48),failures=view.ReadInt64(56);uint changed=view.ReadUInt32(64);
                if(baseline)Require(failures>0,"Old original-Present forwarding issue not reproduced");
                else Require(reads>0&&cycles==0&&failures==0&&changed==0&&!process.HasExited,"Legacy overlay/original Present failed");
                results.Add(new{arch,api,format,actualApi,actualFormat,baseline,passed=true,status="captured",reads,calls,cycles,failures,changed,connectionError});
            }
            catch(Exception error){results.Add(new{arch,api,format,baseline,passed=false,error=error.ToString()});Environment.ExitCode=1;}
            finally{if(process is not null){if(!process.HasExited){process.CloseMainWindow();if(!process.WaitForExit(2000)){process.Kill();process.WaitForExit(2000);}}process.Dispose();}
                File.WriteAllText(Path.Combine(root,"results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        }
    }
    internal static void Dx12(string root,bool baseline)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        foreach(string arch in new[]{"x64","x86"})foreach(string vendor in new[]{"NVIDIA","AMD"})
        foreach(string mode in baseline?new[]{"sdr","sdr10"}:new[]{"sdr","sdr10","fp16","pq"})
        foreach(bool overlay in baseline?new[]{true}:new[]{false,true})
        {
            Process? process=null;
            try
            {
                bool hdr=mode is "fp16" or "pq";bool useOverlay=baseline?mode=="sdr":overlay;
                var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,$"GameHdrDx12Sample.{arch}.exe"),mode+" "+vendor+(useOverlay?" overlay":"")+(mode=="sdr10"?" alpha0":"")){UseShellExecute=false};
                process=Process.Start(info)!;MemoryMappedFile? map=null;var timer=Stopwatch.StartNew();
                while(map is null&&timer.ElapsedMilliseconds<8000){Require(!process.HasExited,"Fixture exited");try{map=MemoryMappedFile.OpenExisting($"Local\\SnapRec.HdrDx12.State.{process.Id}");}catch(FileNotFoundException){Thread.Sleep(10);}}
                Require(map is not null,"Fixture map missing");using var opened=map!;using var view=opened.CreateViewAccessor(0,120,MemoryMappedFileAccess.ReadWrite);
                while(view.ReadInt32(16)==0&&timer.ElapsedMilliseconds<8000)Thread.Sleep(10);Require(view.ReadInt32(16)==1,"Fixture initialization failed");
                var window=new IntPtr(view.ReadInt64(8));while(!WindowCapture.TryClientBounds(window,out _)&&timer.ElapsedMilliseconds<8000)Thread.Sleep(10);
                var s=new Settings(Path.Combine(root,$"{arch}-{vendor}-{mode}-{overlay}.ini")){CaptureTarget="GameWindow",CaptureWindowClientOnly=true,CaptureWindowHandle=window.ToInt64(),CaptureWindowProcessId=process.Id,Codec=hdr?"HEVC":"H264",DirectEncoder="CPU",EncodingMode="Direct",H265SoftwareEncoder="x265",H265Hdr=hdr,Container="mkv"};
                int reads=0;string? connectionError=null;
                try
                {
                    for(int cycle=0;cycle<(baseline?1:2);cycle++)
                    {
                        using(var connection=D3D12HookConnection.Open(s))
                        {
                            s.Area=hdr?GameHdrGameSource.Prepare(s):D3D12GameSource.Prepare(s);
                            using DirectRecordingSession.IFrameSource source=hdr?new GameHdrGameSource(s):new D3D12GameSource(s);
                            var pixels=new byte[checked(s.Area.Width*s.Area.Height*(hdr?8:4))];timer.Restart();
                            while(timer.ElapsedMilliseconds<250)
                            {
                                if(source.Read(pixels)>0)
                                {
                                    reads++;
                                    if(!hdr){int right=((s.Area.Height/4)*s.Area.Width+s.Area.Width*3/4)*4;Require(Math.Abs(pixels[right]-50)<=1&&Math.Abs(pixels[right+1]-125)<=1&&Math.Abs(pixels[right+2]-199)<=1&&pixels[right+3]==255,"SDR channel order, RGB10 rounding or opaque alpha mismatch");}
                                    else if(mode=="fp16"){var halves=MemoryMarshal.Cast<byte,Half>(pixels);int right=((s.Area.Height/4)*s.Area.Width+s.Area.Width*3/4)*4;Require((float)halves[right]==4&&(float)halves[right+1]==1&&(float)halves[right+2]==.25f,"FP16 source changed");}
                                }
                                Thread.Sleep(10);
                            }
                        }
                        if(!baseline&&mode=="sdr10"&&cycle==0){int old=view.ReadInt32(60);view.Write(56,1);timer.Restart();while(view.ReadInt32(60)==old&&timer.ElapsedMilliseconds<5000)Thread.Sleep(10);Require(view.ReadInt32(60)>old,"Resize command timed out");}
                    }
                }
                catch(Exception error){connectionError=error.ToString();if(!baseline)throw;}
                ulong calls=view.ReadUInt64(96),cycles=view.ReadUInt64(104);uint changed=view.ReadUInt32(112),failures=view.ReadUInt32(116);
                if(baseline){if(mode=="sdr")Require(cycles>0&&changed!=0,"Old DX12 overlay issue not reproduced");else Require(reads==0&&connectionError is not null,"Old DX12 RGB10 refusal not reproduced");}
                else Require(reads>0&&cycles==0&&changed==0&&failures==0&&!process.HasExited&&view.ReadInt32(36)>=0,"DX12 overlay/original Present failure");
                results.Add(new{arch,vendor,mode,overlay=useOverlay,baseline,passed=true,reads,calls,cycles,changed,failures,format=view.ReadInt32(20),gpuVendor=view.ReadInt32(64),connectionError});
            }
            catch(Exception error){results.Add(new{arch,vendor,mode,overlay,baseline,passed=false,error=error.ToString()});Environment.ExitCode=1;}
            finally{if(process is not null){if(!process.HasExited){process.CloseMainWindow();if(!process.WaitForExit(3000)){process.Kill();process.WaitForExit(3000);}}process.Dispose();}}
            File.WriteAllText(Path.Combine(root,"results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        }
    }
}
