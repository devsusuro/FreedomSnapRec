using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class LegacyDrawTests
{
    static void Require(bool ok,string message){if(!ok)throw new IOException(message);}
    internal static void Run(string root,bool baseline)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        foreach(string arch in new[]{"x86","x64"})foreach(string api in new[]{"1","2","3","5","6","7","2-3d","3-3d","5-3d","6-3d","7-3d"})foreach(bool overlay in baseline?new[]{true}:new[]{false,true})
        {
            Process? process=null;
            try{
                var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,$"DirectDrawCaptureSample.{arch}.exe")){UseShellExecute=false};info.Environment["SNAPREC_DRAW_API"]=api;if(overlay)info.Environment["SNAPREC_TEST_OVERLAY"]="1";
                process=Process.Start(info)!;MemoryMappedFile? map=null;var clock=Stopwatch.StartNew();
                while(map is null&&clock.ElapsedMilliseconds<8000){Require(!process.HasExited,"Fixture exited before metadata");try{map=MemoryMappedFile.OpenExisting($"Local\\SnapRec.DrawFixture.{process.Id}");}catch(FileNotFoundException){Thread.Sleep(10);}}
                Require(map is not null,"No fixture metadata");using var opened=map!;using var view=opened.CreateViewAccessor(0,72,MemoryMappedFileAccess.Read);
                while(view.ReadInt32(16)==0&&clock.ElapsedMilliseconds<8000)Thread.Sleep(10);
                if(view.ReadInt32(16)<0){results.Add(new{arch,api,overlay,passed=true,status="renderer-unavailable",hr=$"0x{unchecked((uint)view.ReadInt32(20)):X8}"});continue;}
                Require(view.ReadInt32(16)==1,"Fixture not ready");int version=int.Parse(api.Split('-')[0]);int renderer=api.Contains("3d")?version==7?7:version==6?3:version==5?2:1:0;
                Require(view.ReadInt32(24)==version&&view.ReadInt32(28)==renderer,"Wrong legacy API/renderer initialized");
                while(view.ReadUInt64(32)==0&&clock.ElapsedMilliseconds<8000&&!process.HasExited)Thread.Sleep(10);Require(view.ReadUInt64(32)>0,"No original rendered frame");
                var s=new Settings(Path.Combine(root,$"{arch}-{api}-{overlay}.ini")){CaptureTarget="GameWindow",CaptureWindowClientOnly=true,CaptureWindowHandle=view.ReadInt64(8),CaptureWindowProcessId=process.Id,EncodingMode="Direct",Codec="H264",H264Hdr=false};
                DirectXImage? image=null;string? error=null;
                try{image=DirectXScreenshot.Read(s,_=>true);}catch(Exception e){error=e.ToString();if(!baseline)throw;}
                ulong calls=view.ReadUInt64(40),failures=view.ReadUInt64(48),cycles=view.ReadUInt64(56);uint changed=view.ReadUInt32(64);
                if(baseline)Require(calls>0&&failures>0,"Old overlay forwarding failure not reproduced");
                else{
                    Require(image is not null&&!process.HasExited&&failures==0&&cycles==0&&changed==0,"Original draw failed or overlay loop/table mutation");var pixels=image!.Pixels;
                    Require(Math.Abs(pixels[0]-230)<=2&&Math.Abs(pixels[1]-38)<=2&&Math.Abs(pixels[2]-26)<=2&&pixels[3]==255,"Legacy renderer image color mismatch");
                    foreach(string format in new[]{"PNG","JPG"}){
                        string saved=ScreenshotService.Save(new(image.Bounds,new IntPtr(s.CaptureWindowHandle),"DirectX",false,root,format,95,444,Prefix:$"{arch}-{api}-{overlay}-"),pixels);
                        using var bitmap=new Bitmap(saved);var color=bitmap.GetPixel(2,2);Require(bitmap.Size==image.Bounds.Size&&Math.Abs(color.B-230)<8&&Math.Abs(color.G-38)<8&&Math.Abs(color.R-26)<8,"Saved legacy image differs");
                    }
                    using var connection=D3D12HookConnection.Open(s);var again=DirectXScreenshot.Read(s,_=>true);Require(again.Bounds.Size==image.Bounds.Size,"Reconnection size changed");
                }
                results.Add(new{arch,api,renderer,overlay,baseline,passed=true,status=baseline?"baseline-reproduced":"captured",frames=view.ReadUInt64(32),calls,failures,cycles,changed,error});
            }catch(Exception e){Environment.ExitCode=1;results.Add(new{arch,api,overlay,passed=false,error=e.ToString()});}
            finally{if(process is not null){if(!process.HasExited){process.CloseMainWindow();if(!process.WaitForExit(2000)){process.Kill();process.WaitForExit(2000);}}process.Dispose();}File.WriteAllText(Path.Combine(root,"results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        }
    }
}
