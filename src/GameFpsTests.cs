using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class GameFpsTests
{
    static void Require(bool ok,string message){if(!ok)throw new IOException(message);}
    static void Pump(){Application.DoEvents();Thread.Sleep(15);}
    static void Until(Func<bool> condition,Action? update=null,int timeout=8000){var clock=Stopwatch.StartNew();bool ok=condition();while(!ok&&clock.ElapsedMilliseconds<timeout){update?.Invoke();Pump();ok=condition();}Require(ok,"FPS test timed out");}
    static readonly TextOverlayOptions Options=new(Text:"61.25",FontSize:24,Color:unchecked((int)0xffffff00),Outline:1,Shadow:0,Transparency:25,X:.5f,Y:.5f);
    internal static void Run(string root,bool focused=false)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");ToolPaths.Configure(new Settings(Path.Combine(root,"tools.ini")){ToolsFolder=Path.GetFullPath("outputs/FreedomSnapRec/tools")});var results=new List<object>();
        foreach(string arch in focused?new[]{"x64"}:new[]{"x64","x86"})foreach(string vendor in focused?new[]{"NVIDIA"}:new[]{"NVIDIA","AMD"})foreach(string format in focused?new[]{"bgra"}:new[]{"bgra","rgb10"})foreach(bool unit in new[]{true,false})Case(arch,vendor,format,unit,false);
        foreach(string arch in focused?new[]{"x64"}:new[]{"x64","x86"})Case(arch,"NVIDIA","bgra",true,true);
        void Case(string arch,string vendor,string format,bool unit,bool flip)
        {
            Process? process=null;
            try{
                process=Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,$"GameFpsSample.{arch}.exe"),$"{vendor} {format} {(unit?"unit":"hook")} {(flip?"flip":"")}"){UseShellExecute=false})!;
                MemoryMappedFile? map=null;Until(()=>{try{map=MemoryMappedFile.OpenExisting($"Local\\SnapRec.FpsFixture.{process.Id}");return true;}catch(FileNotFoundException){return false;}});
                using var opened=map!;using var view=opened.CreateViewAccessor(0,128+4*1024*1024,MemoryMappedFileAccess.ReadWrite);Until(()=>view.ReadInt32(4)!=0);Require(view.ReadInt32(4)==1,"Fixture initialization failed");
                var window=new IntPtr(view.ReadInt64(8));var s=new Settings(Path.Combine(root,$"{arch}-{vendor}-{format}-{unit}-{flip}.ini")){ToolsFolder=Path.GetFullPath("outputs/FreedomSnapRec/tools"),CaptureTarget="GameWindow",CaptureWindowClientOnly=true,CaptureWindowHandle=window.ToInt64(),CaptureWindowProcessId=process.Id,EncodingMode="Direct",Codec="H264",DirectEncoder="CPU",FpsOverlay=Options,H264Hdr=false};
                using var connection=unit?null:D3D12HookConnection.Open(s);using var publisher=new GameFpsPublisher(window,process.Id);
                Action update=()=>publisher.Publish(Options);update();
                
                {
                    Until(()=>publisher.Drawing&&publisher.Drawn>=3,update);Require(view.ReadInt64(40)==0,"Game pipeline state changed");
                    if(unit){Snapshot(Options);Require(view.ReadInt64(32)==0&&view.ReadInt64(24)>0,"Back-buffer restore or GPU draw failed");}
                    else{
                        s.Area=D3D12GameSource.Prepare(s);using var source=new D3D12GameSource(s);var pixels=new byte[s.Area.Width*s.Area.Height*4];int reads=0;
                        Until(()=>reads>=5,()=>{update();if(source.Read(pixels)>0){reads++;for(int i=0;i<pixels.Length;i+=4)Require(Math.Abs(pixels[i]-230)<=1&&Math.Abs(pixels[i+1]-38)<=1&&Math.Abs(pixels[i+2]-26)<=1,"Display-only FPS leaked into capture");}});
                    }
                    int old=view.ReadInt32(76);view.Write(72,1);Until(()=>view.ReadInt32(76)>old,update);Require(view.ReadInt32(48)>=0,"Resize failed with overlay resources bound");
                    connection?.Dispose();using var resized=unit?null:D3D12HookConnection.Open(s);if(!unit)s.Area=D3D12GameSource.Prepare(s);Until(()=>publisher.Drawing,update);
                    if(unit){var next=Options with{Text="27.50",X=.9f,Y=.1f,Transparency=0};publisher.Publish(next);Until(()=>publisher.Drawn>=8,()=>publisher.Publish(next));Snapshot(next);}
                    if(!unit&&arch=="x64"&&vendor=="NVIDIA"&&format=="bgra"){Recording(s,root,1,update);Recording(s,root,2,update);}
                    Require(view.ReadInt64(40)==0&&view.ReadInt64(32)==0,"Overlay corrupted game state or pixels");
                    // With no keepalive, native display must expire on its own.
                    Thread.Sleep(2200);long expiredCount=publisher.Drawn;Thread.Sleep(300);Require(!publisher.Drawing&&publisher.Drawn==expiredCount,"Expired overlay lease kept drawing");
                    update();Until(()=>publisher.Drawing,update);
                    if(unit&&arch=="x64"&&vendor=="NVIDIA"&&format=="bgra"){
                        publisher.Dispose();GameFpsPublisher? replacement=null;
                        Until(()=>{try{replacement=new GameFpsPublisher(window,process.Id);return true;}catch(IOException){return false;}});
                        using var fresh=replacement!;var changed=Options with{Text="33.33"};fresh.Publish(changed);Until(()=>fresh.Drawing,()=>fresh.Publish(changed));Snapshot(changed,fresh);
                    }
                }
                results.Add(new{arch,vendor,format,unit,flip,passed=true,frames=view.ReadInt64(16),overlayPixels=view.ReadInt32(88),restoreErrors=view.ReadInt64(32),stateErrors=view.ReadInt64(40)});
                void Snapshot(TextOverlayOptions options,GameFpsPublisher? writer=null)
                {
                    // Ask the fixture to copy pixels immediately after GPU draw,
                    // before Present/restoration; compare with the CPU reference.
                    int version=view.ReadInt32(96);view.Write(72,5);Until(()=>view.ReadInt32(96)>version,()=>(writer??publisher).Publish(options));
                    using var guard=Mutex.OpenExisting($"Local\\SnapRec.FpsFixture.{process.Id}.lock");Require(guard.WaitOne(1000),"Snapshot lock");byte[] raw;int w,h;
                    try{w=view.ReadInt32(104);h=view.ReadInt32(108);raw=new byte[view.ReadInt32(100)];view.ReadArray(128,raw,0,raw.Length);}finally{guard.ReleaseMutex();}
                    if(format=="rgb10"){var converted=new byte[raw.Length];for(int i=0;i<raw.Length;i+=4){uint value=System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(i));converted[i]=(byte)((((value>>20)&1023)*255+511)/1023);converted[i+1]=(byte)((((value>>10)&1023)*255+511)/1023);converted[i+2]=(byte)(((value&1023)*255+511)/1023);converted[i+3]=255;}raw=converted;}
                    var expected=new byte[raw.Length];for(int i=0;i<expected.Length;i+=4){expected[i]=raw[0];expected[i+1]=raw[1];expected[i+2]=raw[2];expected[i+3]=255;}using var raster=new TextOverlayRenderer(options);raster.Composite(expected,new(w,h));int max=0;for(int i=0;i<raw.Length;i++)max=Math.Max(max,Math.Abs(raw[i]-expected[i]));Require(max<=3,$"GPU raster differs from CPU reference: {max}");Require(view.ReadInt32(88)>50,"No visible glyph pixels");
                    ScreenshotService.Save(new(new(0,0,w,h),IntPtr.Zero,"DirectX",false,root,"PNG",95,444,Prefix:$"{arch}-{vendor}-{format}-{version}-"),raw);
                }
            }catch(Exception e){Environment.ExitCode=1;results.Add(new{arch,vendor,format,unit,flip,passed=false,error=e.ToString()});}
            finally{if(process is not null){if(!process.HasExited){process.CloseMainWindow();if(!process.WaitForExit(2000)){process.Kill();process.WaitForExit(2000);}}process.Dispose();}File.WriteAllText(Path.Combine(root,"results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        }
    }
    internal static void Recording(Settings original,string root,int mode,Action update)
    {
        // The outer test owns the hook connection; recording borrows its clean
        // stream. Lossless FFV1 makes accidental display-layer pixels visible.
        var s=original.Snapshot();s.OutputFolder=Path.Combine(root,"record-mode"+mode);Directory.CreateDirectory(s.OutputFolder);s.Codec="FFV1";s.Ffv1Encoder="CPU";s.Container="mkv";s.Mode="화면만";s.Fps=10;s.FixedFps=true;s.SystemAudio=s.Microphone=s.Webcam=s.Cursor=s.TextOverlayEnabled=s.DrawingEnabled=false;s.FpsDisplayMode=mode;s.FpsOverlay=Options;s.FpsShowSuffix=false;
        using var recording=new DirectRecordingSession(s,()=>new D3D12GameSource(s));var done=new TaskCompletionSource<(bool,string)>();recording.Completed+=(ok,message)=>done.TrySetResult((ok,message));recording.Start();Until(()=>recording.Frames>=8,update);recording.Stop();Until(()=>done.Task.IsCompleted,update,30000);Require(done.Task.Result.Item1,"Recording failed: "+done.Task.Result.Item2);
        string video=Directory.GetFiles(s.OutputFolder,"*.mkv").OrderByDescending(File.GetLastWriteTimeUtc).First();string decoded=Path.Combine(s.OutputFolder,"decoded.bgra");
        var info=new ProcessStartInfo(Path.GetFullPath("outputs/FreedomSnapRec/tools/ffmpeg.exe")){UseShellExecute=false,CreateNoWindow=true};foreach(string arg in new[]{"-v","error","-y","-i",video,"-frames:v","1","-pix_fmt","bgra","-f","rawvideo",decoded})info.ArgumentList.Add(arg);using var ffmpeg=Process.Start(info)!;Require(ffmpeg.WaitForExit(10000)&&ffmpeg.ExitCode==0,"Decode failed");var pixels=File.ReadAllBytes(decoded);int yellow=0;for(int i=0;i<pixels.Length;i+=4)if(pixels[i]<100&&pixels[i+1]>130&&pixels[i+2]>130)yellow++;Require(mode==1?yellow==0:yellow>30,$"FPS recording mode {mode} has {yellow} glyph pixels");
    }
}
