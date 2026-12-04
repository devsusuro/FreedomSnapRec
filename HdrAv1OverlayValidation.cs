using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;

// Uses the production session/compositor/encoders with synthetic screen, camera
// and audio. No forms, desktop capture, input hooks or physical devices are opened.
internal static class HdrAv1OverlayValidation
{
 internal sealed record Result(string Directory,bool Passed);
 internal static async Task<Result> RunAsync(string toolsFolder,string outputRoot,bool otherSoftware=false)
 {
  string tools=Path.GetFullPath(toolsFolder),root=Path.Combine(Path.GetFullPath(outputRoot),"AV1-HDR-OVERLAYS-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(root);var tests=new List<object>();
  async Task Case(string name,Func<Task<object>> run){try{tests.Add(new{name,passed=true,detail=await run()});}catch(Exception e){tests.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"progress.json"),JsonSerializer.Serialize(tests,new JsonSerializerOptions{WriteIndented=true}));}
  foreach(string vendor in otherSoftware?new[]{"rav1e","libaom-av1"}:new[]{"CPU","AMD"})foreach(string container in new[]{"mp4","mkv","webm"})foreach(string timing in new[]{"During","After"})foreach(int size in new[]{50,150})await Case(vendor+container+timing+size,()=>Record(root,tools,vendor,container,timing,size,false));
  foreach(string vendor in otherSoftware?new[]{"rav1e","libaom-av1"}:new[]{"CPU","AMD"})await Case(vendor+" independent layers and drawing history",()=>Record(root,tools,vendor,"mkv","During",50,true));
  bool passed=tests.All(t=>(bool)t.GetType().GetProperty("passed")!.GetValue(t)!);File.WriteAllText(Path.Combine(root,"result.json"),JsonSerializer.Serialize(new{passed,tests,implementedStage=4,otherSoftware,actualHdrMonitorVerified=false,actualCaptureApisVerified=false,physicalWebcamUsed=false,syntheticWebcam=true,uiTestsRun=false,physicalWebcamSupplement="verification/physical-webcam-HDR-20261029/report.md"},new JsonSerializerOptions{WriteIndented=true}));return new(root,passed);
 }
 static Settings Config(string root,string tools,string name,string vendor,string container,string timing,int percent)=>new(Path.Combine(root,name+".ini"))
 {Av1Hdr=true,Codec="AV1",Av1SoftwareEncoder=vendor is "rav1e" or "libaom-av1"?vendor:"SVT-AV1",DirectEncoder=vendor=="AMD"?"AMD":"CPU",EncodingMode="Direct",Container=container,CaptureTarget="Rectangle",CaptureApi=timing=="During"?"WindowsGraphicsCapture":"DesktopDuplication",Area=new(0,0,320,192),Fps=20,FixedFps=true,Quality=90,ToolsFolder=tools,OutputFolder=Path.Combine(root,name),Mode="화면+소리",SystemAudio=true,Microphone=false,AudioCodec=container=="webm"?"Opus":"AAC",SampleRate=48000,AudioCompressionTiming=timing,Cursor=true,TextOverlayEnabled=true,TextOverlayShowPreview=false,Webcam=true,WebcamSaveMode="Overlay",WebcamShowPreview=false,MouseShowEffects=false,WebcamSize=percent,WebcamHeightSize=percent,WebcamX=1,WebcamY=1,WebcamCropRegion=new(.25f,.25f,.5f,.5f),WebcamBlur=2,WebcamMosaic=4,TextOverlay=new("AV1 HDR",FontSize:18,Color:Color.White.ToArgb(),Outline:1,Shadow:1,Transparency:25,X:0,Y:0),SvtAv1Preset="10",KeyframeInterval=.5m,KeyframeUnit="Seconds"};
 static MouseEffectOptions Effects()=>new(CursorPercent:150,Highlight:true,HighlightSize:30,Left:new(Enabled:true,Shape:"Disc",Animation:"Grow"),Right:new(Enabled:true,Shape:"Disc",Animation:"Shrink",Red:60,Green:130,Blue:255),Middle:new(Enabled:true,Shape:"Disc",Animation:"None",Red:70,Green:220,Blue:110));
 internal static async Task<object> Record(string root,string tools,string vendor,string fmt,string timing,int percent,bool isolate,string audioCodec="")
 {
  string name=vendor+fmt+timing+percent+(isolate?"isolation":"")+audioCodec;var s=Config(root,tools,name,vendor,fmt,timing,percent);if(audioCodec.Length>0)s.AudioCodec=audioCodec;s.MouseEffects=Effects();s.Drawing.SetEnabled(true);s.Drawing.Commit(new(DrawingTool.Line,[new(.1f,.5f),new(.9f,.5f)],new(Color.Red.ToArgb(),6)));s.Drawing.CommitErase([new(.5f,.5f)],15,s.Area.Size);
  var baseline=HdrOverlayValidation.Solid(s.Area.Size);AudioCaptureSession? audio=null;using var session=new DirectRecordingSession(s,()=>new Source(s.Area.Size),(ss,p)=>audio=new AudioCaptureSession(ss,p,[WaveFormat.CreateIeeeFloatWaveFormat(48000,2)]),_=>new Camera(),validateHdrMonitor:false);session.HdrWhiteForTest=_=>percent==50?80:203;
  session.MouseFrame=()=>{long now=Stopwatch.GetTimestamp(),when=now-Stopwatch.Frequency/10;return new(new Point(40,145),Cursors.Arrow.Handle,true,[new(new Point(85,155),0,when),new(new Point(135,155),1,when),new(new Point(185,155),2,when)],now);};
  byte[]? latest=null;long observations=0;session.HdrComposedFrame=frame=>{Volatile.Write(ref latest,(byte[])frame.Clone());Interlocked.Increment(ref observations);};var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));using var cancel=new CancellationTokenSource();Task feed=Task.CompletedTask;bool started=false;int isolatedLayers=0;
  async Task<byte[]> Sample(){long at=Interlocked.Read(ref observations);await Until(()=>Interlocked.Read(ref observations)>=at+3,"composite frames");return Volatile.Read(ref latest)!;}
  void Switch(bool camera,bool text,bool cursor,bool effects,bool drawing){session.SetWebcamInput(camera);session.SetTextOverlay(text);session.SetCursorCapture(cursor);s.MouseEffects=effects?Effects():new(CursorPercent:150);s.Drawing.SetEnabled(drawing);}
  try
  {
   session.Start();started=true;feed=Feed(audio!,cancel.Token);await Until(()=>Volatile.Read(ref latest) is {} f&&Different(f,baseline,new(290,160,20,20),s.Area.Size)>30,"camera composite");var initial=await Sample();if(Different(initial,baseline,new(0,0,120,45),s.Area.Size)<20)throw new IOException("Text missing from all-layer composite");
   // A partial erase must reveal the HDR source at the middle of the stroke.
   if(percent==50&&Different(initial,baseline,new(155,94,4,4),s.Area.Size)!=0)throw new IOException("Partial erase damaged the HDR background");
   s.Drawing.Clear();Switch(false,false,false,false,true);await Sample();double offStart=session.Elapsed.TotalSeconds;await Task.Delay(220);var off=await Sample();if(!off.SequenceEqual(baseline))throw new IOException("Cleared/disabled layers left a ghost");double offTime=(offStart+session.Elapsed.TotalSeconds)/2;
   session.TogglePause();double paused=session.Elapsed.TotalSeconds;await Task.Delay(180);if(Math.Abs(session.Elapsed.TotalSeconds-paused)>.025)throw new IOException("Paused time entered the recording");session.TogglePause();
   s.Drawing.Undo();Switch(true,true,true,true,true);var restored=await Sample();if(Different(restored,baseline,new(290,160,20,20),s.Area.Size)<30)throw new IOException("Camera failed to return");double restoredTime=session.Elapsed.TotalSeconds-.05;
   if(isolate)
   {
    var areas=new[]{new Rectangle(260,150,40,30),new Rectangle(0,0,120,45),new Rectangle(30,135,45,45),new Rectangle(75,145,125,30),new Rectangle(210,93,30,6)};
    for(int layer=0;layer<5;layer++)
    {
     Switch(layer==0,layer==1,layer==2,layer==3,layer==4);var frame=await Sample();if(Different(frame,baseline,areas[layer],s.Area.Size)<3)throw new IOException("Independent layer missing: "+layer);isolatedLayers++;
     if(layer==3)foreach(int x in new[]{85,135,185})if(Different(frame,baseline,new(x-4,151,8,8),s.Area.Size)<3)throw new IOException("Click animation missing: "+x);
     if(layer==4){s.Drawing.Clear();if(!(await Sample()).SequenceEqual(baseline))throw new IOException("Drawing clear ghost");s.Drawing.Undo();if(Different(await Sample(),baseline,areas[layer],s.Area.Size)<3)throw new IOException("Drawing undo did not restore");s.Drawing.Redo();if(!(await Sample()).SequenceEqual(baseline))throw new IOException("Drawing redo ghost");s.Drawing.Undo();}
     Switch(false,false,false,false,false);if(!(await Sample()).SequenceEqual(baseline))throw new IOException("Layer OFF left cached pixels: "+layer);
    }
   }
   await Task.Delay(120);session.Stop();cancel.Cancel();await feed;var completion=await done.Task.WaitAsync(TimeSpan.FromSeconds(60));if(!completion.Item1)throw new IOException(completion.Item2);string file=Directory.GetFiles(s.OutputFolder,"*."+fmt).Single();
   string json=await Run(tools,root,name+"-probe","ffprobe.exe",["-v","error","-select_streams","v:0","-show_streams","-show_frames","-of","json",file]);using var doc=JsonDocument.Parse(json);var stream=doc.RootElement.GetProperty("streams")[0];var frames=doc.RootElement.GetProperty("frames").EnumerateArray().ToArray();if(stream.GetProperty("profile").GetString()!="Main"||stream.GetProperty("width").GetInt32()!=320||stream.GetProperty("height").GetInt32()!=192||frames.Length<12)throw new IOException("AV1 profile/size/frames mismatch");HdrAv1Validation.CheckMastering(stream);
   foreach(var frame in frames)foreach(var pair in new[]{("pix_fmt","yuv420p10le"),("color_transfer","smpte2084"),("color_primaries","bt2020"),("color_space","bt2020nc"),("color_range","tv")})if(frame.GetProperty(pair.Item1).GetString()!=pair.Item2)throw new IOException("HDR frame signaling lost: "+pair.Item1);
   await Run(tools,root,name+"-decode","ffmpeg.exe",["-v","error","-xerror","-i",file,"-f","null","-"]);await Run(tools,root,name+"-seek","ffmpeg.exe",["-v","error","-ss","0.3","-i",file,"-frames:v","1","-f","null","-"]);
   async Task<byte[]> Pixels(string phase,double time){string raw=Path.Combine(root,name+"-"+phase+".yuv");await Run(tools,root,name+"-"+phase,"ffmpeg.exe",["-v","error","-ss",time.ToString("F4",System.Globalization.CultureInfo.InvariantCulture),"-i",file,"-frames:v","1","-pix_fmt","yuv420p10le","-f","rawvideo",raw]);return File.ReadAllBytes(raw);}
   var decodedOff=await Pixels("off",offTime);var reference=HdrRecordingOptions.Convert(baseline,s.Area.Size,false);foreach(var p in new[]{new Point(10,10),new Point(220,96),new Point(300,170),new Point(40,150),new Point(85,155),new Point(135,155),new Point(185,155),new Point(315,5)}){int i=(p.Y*320+p.X)*2;if(Math.Abs(BinaryPrimitives.ReadUInt16LittleEndian(decodedOff.AsSpan(i))-BinaryPrimitives.ReadUInt16LittleEndian(reference.AsSpan(i)))>24)throw new IOException("Encoded OFF frame retained an overlay or clipped HDR: "+p);}
   var decodedOn=await Pixels("restored",restoredTime);int cam=(170*320+300)*2;if(Math.Abs(BinaryPrimitives.ReadUInt16LittleEndian(decodedOn.AsSpan(cam))-BinaryPrimitives.ReadUInt16LittleEndian(reference.AsSpan(cam)))<10)throw new IOException("Encoded ON frame lost the restored camera");
   string sound=Path.Combine(root,name+".f32");await Run(tools,root,name+"-audio","ffmpeg.exe",["-v","error","-i",file,"-map","0:a:0","-ac","1","-ar","48000","-f","f32le",sound]);var samples=MemoryMarshal.Cast<byte,float>(File.ReadAllBytes(sound));double sum=0;foreach(float sample in samples)sum+=sample*sample;double duration=samples.Length/48000.0;if(Math.Sqrt(sum/Math.Max(1,samples.Length))<.02||Math.Abs(duration-session.Elapsed.TotalSeconds)>.25)throw new IOException("Audio signal/timeline mismatch");
   File.WriteAllText(Path.Combine(root,name+"-finalization.log"),session.FinalizationLog);return new{file,vendor,fmt,timing,percent,audioCodec=s.AudioCodec,referenceWhiteNits=percent==50?80:203,frames=frames.Length,isolatedLayers,offTime,restoredTime,audioDuration=duration,elapsed=session.Elapsed.TotalSeconds,allOffRawMatchesHdrSource=true,encodedOffAndOnVerified=true,displayPreviewsDisabled=true,syntheticInputs=true,actualCaptureApiInvoked=false};
  }
  finally{if(started&&session.Active&&!session.Finalizing)session.Stop();cancel.Cancel();await feed;if(started&&!done.Task.IsCompleted)try{await done.Task.WaitAsync(TimeSpan.FromSeconds(60));}catch{}}
 }
 static int Different(byte[] a,byte[] b,Rectangle bounds,Size size){int changed=0;for(int y=bounds.Top;y<bounds.Bottom;y++)for(int x=bounds.Left;x<bounds.Right;x++){int i=(y*size.Width+x)*8;if(!a.AsSpan(i,8).SequenceEqual(b.AsSpan(i,8)))changed++;}return changed;}
 static async Task Until(Func<bool> condition,string label){var time=Stopwatch.StartNew();while(!condition()){if(time.Elapsed.TotalSeconds>8)throw new TimeoutException(label);await Task.Delay(10);}}
 static Task<string> Run(string tools,string root,string name,string exe,IEnumerable<string> args)=>HdrAmdValidation.Run(tools,root,name,exe,args);
 static async Task Feed(AudioCaptureSession audio,CancellationToken token){int n=0;while(!token.IsCancellationRequested){float[] wave=new float[1920];for(int i=0;i<960;i++,n++)wave[i*2]=wave[i*2+1]=(float)(.1*Math.Sin(2*Math.PI*440*n/48000));audio.FeedForTest(0,MemoryMarshal.AsBytes(wave.AsSpan()).ToArray());await Task.Delay(20);}}
 sealed class Source(Size size):DirectRecordingSession.IFrameSource{readonly byte[] pixels=HdrOverlayValidation.Solid(size);int reads;public int Read(byte[] target){Thread.Sleep(3);if(reads++%20!=0)return 0;pixels.CopyTo(target,0);return 1;}public void MoveTo(Point p){}public void Dispose(){}}
 sealed class Camera:IWebcamFrames{public int Width=>64;public int Height=>48;public int Fps=>30;public async Task Read(byte[] pixels,CancellationToken token){await Task.Delay(20,token);for(int y=0;y<Height;y++)for(int x=0;x<Width;x++){int i=(y*Width+x)*4;pixels[i]=(byte)(x*3);pixels[i+1]=(byte)(80+y*3);pixels[i+2]=50;pixels[i+3]=255;}}public void Dispose(){}}
}
