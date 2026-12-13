using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
// Final internal AV1 HDR checks. Uses synthetic screen/camera/audio, never a
// desktop/HDR monitor or live audio device. Timings are measurements, not gates.
internal static class HdrAv1FinalValidation
{
 internal sealed record Result(string Directory,bool Passed);
 internal static async Task<Result> RunAsync(string toolsFolder,string outputRoot)
 {
  string tools=Path.GetFullPath(toolsFolder),root=Path.Combine(Path.GetFullPath(outputRoot),"AV1-HDR-FINAL-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(root);var tests=new List<object>();
  async Task Case(string name,Func<Task<object>> run){try{tests.Add(new{name,passed=true,detail=await run()});}catch(Exception e){tests.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"progress.json"),JsonSerializer.Serialize(tests,new JsonSerializerOptions{WriteIndented=true}));}
  foreach(string encoder in new[]{"CPU","AMD","rav1e","libaom-av1"})
  {
   foreach(var plan in new[]{("mp4","AAC","During"),("mp4","MP3","After"),("mkv","MP3","During"),("mkv","Opus","After"),("webm","Opus","During")})
   await Case(encoder+" "+plan,async()=>
   {
    var recording=await HdrAv1OverlayValidation.Record(root,tools,encoder,plan.Item1,plan.Item3,plan.Item1=="mkv"?150:50,false,plan.Item2);using var detail=JsonDocument.Parse(JsonSerializer.Serialize(recording));string file=detail.RootElement.GetProperty("file").GetString()!;double elapsed=detail.RootElement.GetProperty("elapsed").GetDouble();string name=Path.GetFileNameWithoutExtension(file);
    foreach(double fraction in new[]{.1,.5,.85})await Tool(tools,root,name+"-seek"+fraction,"ffmpeg.exe",["-v","error","-xerror","-ss",(elapsed*fraction).ToString("F4",System.Globalization.CultureInfo.InvariantCulture),"-i",file,"-map","0:v:0","-frames:v","1","-f","null","-"]);
    string a=await Hashes(tools,root,name+"-dav1d",file,"libdav1d"),b=await Hashes(tools,root,name+"-aom",file,"libaom-av1");if(a!=b)throw new IOException("Independent software decoders disagree");return new{recording,seekFractions=new[]{.1,.5,.85},softwareDecoderFramesMatched=a.Split('\n',StringSplitOptions.RemoveEmptyEntries).Length};
   });
   foreach(var size in new[]{new Size(1280,720),new Size(1920,1088)})await Case(encoder+" processing "+size,()=>Performance(root,tools,encoder,size));
  }
  bool passed=tests.All(t=>(bool)t.GetType().GetProperty("passed")!.GetValue(t)!);File.WriteAllText(Path.Combine(root,"result.json"),JsonSerializer.Serialize(new{passed,tests,actualHdrMonitorVerified=false,actualScreenCaptureApisInvoked=false,physicalWebcamUsed=false,syntheticScreenCameraAndAudio=true,realTimePerformanceGuaranteed=false,performanceIncludesCpuConversion=true,uiTestsRun=false},new JsonSerializerOptions{WriteIndented=true}));return new(root,passed);
 }
 static Settings Config(string root,string tools,string encoder,Size size)=>new(Path.Combine(root,"perf-"+encoder+size.Width+".ini"))
 {Av1Hdr=true,Codec="AV1",EncodingMode="Direct",DirectEncoder=encoder=="AMD"?"AMD":"CPU",Av1SoftwareEncoder=encoder is "rav1e" or "libaom-av1"?encoder:"SVT-AV1",Container="mkv",CaptureTarget="Rectangle",CaptureApi="DesktopDuplication",Area=new(Point.Empty,size),Fps=30,FixedFps=true,Quality=75,ToolsFolder=tools,OutputFolder=root,Mode="화면만",SystemAudio=false,Microphone=false,Cursor=true,Webcam=true,WebcamSaveMode="Overlay",WebcamShowPreview=false,TextOverlayEnabled=true,TextOverlayShowPreview=false,MouseShowEffects=false,WebcamSize=30,WebcamHeightSize=30,WebcamX=1,WebcamY=1,WebcamBlur=2,WebcamMosaic=4,WebcamCropRegion=new(.2f,.2f,.6f,.6f),TextOverlay=new("HDR final performance",FontSize:24,Outline:1,Shadow:2),SvtAv1Preset="10",Rav1eSpeed="10",AomCpuUsed="8",KeyframeInterval=1,KeyframeUnit="Seconds",MouseEffects=new(Highlight:true,HighlightSize:100,Left:new(Enabled:true,Shape:"Disc",Animation:"Grow"))};
 static async Task<object> Performance(string root,string tools,string encoder,Size size)
 {
  var s=Config(root,tools,encoder,size);s.Drawing.SetEnabled(true);s.Drawing.Commit(new(DrawingTool.Line,[new(.1f,.5f),new(.8f,.5f)],new(Color.Red.ToArgb(),6)));byte[] source=HdrOverlayValidation.Solid(size);using var camera=new LiveWebcamCompanion(s,"",_=>new Camera(),_=>{});camera.Begin(()=>TimeSpan.Zero);var timeout=Stopwatch.StartNew();while(!camera.Ready){if(timeout.Elapsed.TotalSeconds>5)throw new TimeoutException("Synthetic camera preparation");await Task.Delay(10);}
  using var compositor=new HdrOverlayComposer(_=>203);using var text=new TextOverlayRenderer(s.TextOverlay);using var drawing=new DrawingFrameRenderer();
  byte[] Compose(){var target=(byte[])source.Clone();long now=Stopwatch.GetTimestamp();compositor.Composite(target,size,Point.Empty,camera,s,new(new Point(size.Width/2,size.Height/3),Cursors.Arrow.Handle,true,[new(new Point(size.Width/2+100,size.Height/3),0,now-Stopwatch.Frequency/10)],now),true,true,text,drawing,s.Drawing.Snapshot);return target;}
  // Warm only the compositor/raster cache, not the encoder startup measurement.
  _=Compose();var timer=Stopwatch.StartNew();byte[] composed=Compose();double composeMs=timer.Elapsed.TotalMilliseconds;timer.Restart();byte[] yuv=HdrColorPipeline.FromScRgbHalf(MemoryMarshal.Cast<byte,Half>(composed.AsSpan()),size);double convertMs=timer.Elapsed.TotalMilliseconds;
  string stem="perf-"+encoder+size.Width+"x"+size.Height,prepared=Path.Combine(root,stem+"-prepared.mkv"),pipeline=Path.Combine(root,stem+"-pipeline.mkv");const int preparedFrames=12,pipelineFrames=6;double preparedFinalizeMs,pipelineFinalizeMs;
  timer.Restart();await using(var writer=new HdrAv1Writer(Path.Combine(tools,"ffmpeg.exe"),prepared,s)){for(int i=0;i<preparedFrames;i++)await writer.WriteFrameAsync(yuv);var finish=Stopwatch.StartNew();await writer.CompleteAsync();preparedFinalizeMs=finish.Elapsed.TotalMilliseconds;}double preparedSeconds=timer.Elapsed.TotalSeconds;
  timer.Restart();await using(var writer=new HdrAv1Writer(Path.Combine(tools,"ffmpeg.exe"),pipeline,s)){for(int i=0;i<pipelineFrames;i++){var frame=Compose();var pq=HdrColorPipeline.FromScRgbHalf(MemoryMarshal.Cast<byte,Half>(frame.AsSpan()),size);await writer.WriteFrameAsync(pq);}var finish=Stopwatch.StartNew();await writer.CompleteAsync();pipelineFinalizeMs=finish.Elapsed.TotalMilliseconds;}double pipelineSeconds=timer.Elapsed.TotalSeconds;await camera.StopAsync();
  foreach(string file in new[]{prepared,pipeline}){await Tool(tools,root,Path.GetFileNameWithoutExtension(file)+"-decode","ffmpeg.exe",["-v","error","-xerror","-i",file,"-f","null","-"]);string probe=await Tool(tools,root,Path.GetFileNameWithoutExtension(file)+"-probe","ffprobe.exe",["-v","error","-select_streams","v:0","-count_frames","-show_streams","-of","json",file]);using var data=JsonDocument.Parse(probe);var v=data.RootElement.GetProperty("streams")[0];if(v.GetProperty("width").GetInt32()!=size.Width||v.GetProperty("height").GetInt32()!=size.Height||v.GetProperty("pix_fmt").GetString()!="yuv420p10le"||v.GetProperty("color_transfer").GetString()!="smpte2084"||int.Parse(v.GetProperty("nb_read_frames").GetString()!)!=(file==prepared?preparedFrames:pipelineFrames))throw new IOException("Performance file lost HDR data/frames");HdrAv1Validation.CheckMastering(v);}
  return new{encoder,width=size.Width,height=size.Height,composeMs,convertMs,preparedFrames,preparedSeconds,preparedFps=preparedFrames/preparedSeconds,preparedFinalizeMs,pipelineFrames,pipelineSeconds,pipelineFps=pipelineFrames/pipelineSeconds,pipelineFinalizeMs,prepared,pipeline,syntheticInput=true,screenCaptureMeasured=false,performanceThresholdEnforced=false};
 }
 static async Task<string> Hashes(string tools,string root,string name,string file,string decoder){string output=await Tool(tools,root,name,"ffmpeg.exe",["-v","error","-c:v",decoder,"-i",file,"-map","0:v:0","-an","-pix_fmt","yuv420p10le","-f","framemd5","pipe:1"]);return string.Join('\n',output.Split('\n').Where(s=>s.Length>0&&!s.StartsWith('#')).Select(s=>s.Split(',')[^1].Trim()));}
 static Task<string> Tool(string tools,string root,string name,string exe,IEnumerable<string> args)=>HdrAmdValidation.Run(tools,root,name,exe,args);
 sealed class Camera:IWebcamFrames{public int Width=>64;public int Height=>48;public int Fps=>30;public async Task Read(byte[] pixels,CancellationToken token){await Task.Delay(20,token);for(int y=0;y<Height;y++)for(int x=0;x<Width;x++){int i=(y*Width+x)*4;pixels[i]=(byte)(x*3);pixels[i+1]=(byte)(80+y*3);pixels[i+2]=50;pixels[i+3]=255;}}public void Dispose(){}}
}
