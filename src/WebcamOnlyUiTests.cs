using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class WebcamOnlyUiTests
{
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,F)!.GetValue(o)!;
 static T Prop<T>(object o,string n)=>(T)o.GetType().GetProperty(n,F)!.GetValue(o)!;
 static IEnumerable<Control> All(Control c){foreach(Control k in c.Controls){yield return k;foreach(var a in All(k))yield return a;}}
 static void Mouse(Control c,string method,Point p)=>c.GetType().GetMethod(method,F)!.Invoke(c,[new MouseEventArgs(MouseButtons.Left,1,p.X,p.Y,0)]);
 static void Pump(Task t){var until=DateTime.UtcNow.AddSeconds(65);while(!t.IsCompleted&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}if(!t.IsCompleted)throw new TimeoutException();t.GetAwaiter().GetResult();}
 internal static void Run(string root)
 {
  Directory.CreateDirectory(root);var results=new List<object>();
  void Check(string name,Action action){try{L.Load("ko-KR");action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"webcam-only-ui-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
  Settings Config(string n){string d=Path.Combine(root,n);Directory.CreateDirectory(d);return new Settings(Path.Combine(d,"test.ini")){OutputFolder=d,CaptureTarget="Webcam",SystemAudio=false,Microphone=false,WebcamSaveMode="Overlay",EncodingMode="Direct",DirectEncoder="CPU",Codec="H264",Container="mp4",RecordingDateFormat="None",RecordingPrefix="camera",StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",ActiveWindowScreenshotKey="",KeyframeInterval=0};}
  Check("Defaults, explicit old keys preserved, camera-only keys and target roundtrip",()=>{
   var s=Config("defaults");if(s.LocalSystemAudioToggleKey!="F9"||s.LocalMicrophoneToggleKey!="F10"||s.LocalWebcamToggleKey!="F11"||s.LocalCursorToggleKey!="F12"||s.WebcamOnlyKey!=""||s.LocalWebcamOnlyKey!="")throw new Exception("Defaults");
   s.LocalSystemAudioToggleKey="F6";s.LocalCursorToggleKey="F9";s.WebcamOnlyKey="Alt+F7";s.LocalWebcamOnlyKey="F8";s.Save();var read=new Settings(s.ConfigPath);if(read.CaptureTarget!="Webcam"||read.LocalSystemAudioToggleKey!="F6"||read.LocalCursorToggleKey!="F9"||read.WebcamOnlyKey!="Alt+F7"||read.LocalWebcamOnlyKey!="F8")throw new Exception("Roundtrip");
  });
  Check("All free/aspect edge and corner handles stay within image, preserve aspect",()=>{
   var b=new Rectangle(0,0,800,600);var r=new Rectangle(200,150,320,240);
   foreach(var edge in new[]{RectEdges.Left,RectEdges.Right,RectEdges.Top,RectEdges.Bottom,RectEdges.Left|RectEdges.Top,RectEdges.Right|RectEdges.Top,RectEdges.Left|RectEdges.Bottom,RectEdges.Right|RectEdges.Bottom})foreach(var d in new[]{new Point(25,20),new Point(-900,-900),new Point(900,900)}){
    var free=RectangleHandles.FreeResize(r,b,d,edge);var aspect=RectangleHandles.AspectResize(r,b,d,edge,4.0/3);if(!b.Contains(free)||!b.Contains(aspect)||Math.Abs(aspect.Width-aspect.Height*4.0/3)>1.5)throw new Exception(edge+" bounds/aspect "+aspect);
   }
  });
  Check("Preview mouse edge drag resizes, body drag moves, resize event synchronizes slider",()=>{
   using var c=new WebcamCanvas{Size=new Size(600,500),Percent=40,X=.5f,Y=.5f};c.CreateControl();c.SetFrame(new byte[64*48*4],64,48);int received=0;c.SizePositionChanged+=(p,x,y)=>received=p;
   var r=Prop<Rectangle>(c,"CameraBounds");var p=new Point(r.Right,r.Top+r.Height/2);Mouse(c,"OnMouseDown",p);Mouse(c,"OnMouseMove",new Point(p.X+45,p.Y));Mouse(c,"OnMouseUp",new Point(p.X+45,p.Y));if(received<=40||received!=c.Percent)throw new Exception("Resize not applied");
   float old=c.X;r=Prop<Rectangle>(c,"CameraBounds");p=new Point(r.Left+r.Width/2,r.Top+r.Height/2);Mouse(c,"OnMouseDown",p);Mouse(c,"OnMouseMove",new Point(p.X-20,p.Y));Mouse(c,"OnMouseUp",new Point(p.X-20,p.Y));if(c.X>=old)throw new Exception("Body move");
  });
  Check("Webcam key movement, repeat, resizing and bounds",()=>{
   using var image=new Bitmap(320,240);using var form=new WebcamEffectRegionForm(image,new(.25f,.25f,.5f,.5f),initialDelay:200,repeatDelay:10);
   long now=1000;form.ArrowClock=()=>now;
   var method=typeof(WebcamEffectRegionForm).GetMethod("ProcessCmdKey",F)!;
   void Key(Keys key)=>method.Invoke(form,[Message.Create(IntPtr.Zero,0,IntPtr.Zero,IntPtr.Zero),key]);
   void Release(Keys key)=>typeof(WebcamEffectRegionForm).GetMethod("OnKeyUp",F)!.Invoke(form,[new KeyEventArgs(key)]);
   int Left()=>(int)Math.Round(form.RegionSelection.X*320);
   int Width()=>(int)Math.Round(form.RegionSelection.Width*320);
   Key(Keys.Right);if(Left()!=81)throw new Exception("First step");
   now+=199;Key(Keys.Right);form.RepeatArrow();if(Left()!=81)throw new Exception("Initial delay");
   now++;form.RepeatArrow();if(Left()!=82)throw new Exception("First repeat");
   now+=9;form.RepeatArrow();if(Left()!=82)throw new Exception("Repeat interval");
   now++;form.RepeatArrow();if(Left()!=83)throw new Exception("Second repeat");
   Release(Keys.Right);Key(Keys.Shift|Keys.Left);if(Left()!=83||Width()!=159)throw new Exception("Right edge resize");
   Release(Keys.Left);form.MoveByKey(Keys.Up,false,500);form.MoveByKey(Keys.Down,true,500);
   if(form.RegionSelection.Y!=0||form.RegionSelection.Height!=1)throw new Exception("Bounds");
  });
  Check("Effect ROI all eight handles resize, interior drag moves, full area permits new selection",()=>{
   using var image=new Bitmap(640,480);
   foreach(var e in new[]{RectEdges.Left,RectEdges.Right,RectEdges.Top,RectEdges.Bottom,RectEdges.Left|RectEdges.Top,RectEdges.Right|RectEdges.Top,RectEdges.Left|RectEdges.Bottom,RectEdges.Right|RectEdges.Bottom}){
    using var f=new WebcamEffectRegionForm(image,new(.25f,.25f,.5f,.5f));f.Show();Application.DoEvents();var c=Field<PictureBox>(f,"preview");var r=Prop<Rectangle>(f,"SelectionPixels");var p=new Point(e.HasFlag(RectEdges.Left)?r.Left:e.HasFlag(RectEdges.Right)?r.Right:r.Left+r.Width/2,e.HasFlag(RectEdges.Top)?r.Top:e.HasFlag(RectEdges.Bottom)?r.Bottom:r.Top+r.Height/2);
    Mouse(c,"OnMouseDown",p);Mouse(c,"OnMouseMove",new Point(p.X+12,p.Y+12));Mouse(c,"OnMouseUp",new Point(p.X+12,p.Y+12));if(f.RegionSelection==new RectangleF(.25f,.25f,.5f,.5f))throw new Exception("ROI did not resize "+e);f.Close();
   }
   using var full=new WebcamEffectRegionForm(image,new(0,0,1,1));full.Show();Application.DoEvents();var preview=Field<PictureBox>(full,"preview");var bounds=Prop<Rectangle>(full,"ImageBounds");var a=new Point(bounds.Left+30,bounds.Top+30);Mouse(preview,"OnMouseDown",a);Mouse(preview,"OnMouseUp",new Point(a.X+80,a.Y+70));if(full.RegionSelection.Width>=.9f)throw new Exception("New ROI");var prior=full.RegionSelection;var rr=Prop<Rectangle>(full,"SelectionPixels");a=new(rr.Left+rr.Width/2,rr.Top+rr.Height/2);Mouse(preview,"OnMouseDown",a);Mouse(preview,"OnMouseUp",new Point(a.X+15,a.Y+15));if(full.RegionSelection.X<=prior.X||full.RegionSelection.Size!=prior.Size)throw new Exception("Move ROI");full.Close();
  });
  foreach(string code in new[]{"ko-KR","en-US"})Check(code+": footer gap, Enter save, webcam help and effect buttons, persisted height",()=>{
   L.Load(code);var s=Config("layout-"+code);s.Language=code;s.SettingsWindowHeight=580;s.Save();int resizedHeight;
   using(var f=new EncoderSettingsForm(s)){
    f.Show();Application.DoEvents();int ordinary=f.Height;f.Tabs.SelectedIndex=2;Application.DoEvents();f.Tabs.SelectedIndex=0;Application.DoEvents();if(f.Height!=ordinary)throw new Exception("Tab changes ordinary height");
    var cancel=All(f).OfType<Button>().Single(b=>b.DialogResult==DialogResult.Cancel);if(cancel.Left-f.Save.Right!=cancel.Width||f.AcceptButton!=f.Save||!f.Save.Text.Contains("Enter")||cancel.Height<34)throw new Exception("Footer gap/Enter");
    f.WebcamSeparate.Checked=true;if(f.WebcamOverlay.Checked)throw new Exception("Save modes both selected");f.WebcamOverlay.Checked=true;if(f.WebcamSeparate.Checked)throw new Exception("Save mode radio grouping");var help=f.WebcamSeparate.Parent!.Controls.OfType<Button>().Single();if(help.Text!="?")throw new Exception("Help moved incorrectly");
    foreach(var n in new[]{"blurEffectArea","mosaicEffectArea"}){var button=All(f).OfType<Button>().Single(b=>b.Name==n);if(!button.Text.Contains('\n')||button.Height<45||button.Left<=button.Parent!.Controls.OfType<TrackBar>().Single(t=>t.Name==(button.Name=="blurEffectArea"?"webcamBlurSlider":"webcamMosaicSlider")).Right)throw new Exception("Effect row");}
    f.Height=Math.Min(620,f.SettingsWorkArea.Height);Application.DoEvents();resizedHeight=f.Height;f.Close();
   }
   if(s.SettingsWindowHeight!=resizedHeight||new Settings(s.ConfigPath).SettingsWindowHeight!=580)
       throw new Exception("Closing the dialog should remember the height in memory until a settings save");
   s.Save();
   var reloaded=new Settings(s.ConfigPath);
   using var reopened=new EncoderSettingsForm(reloaded);
   if(reopened.Height!=resizedHeight)throw new Exception("Height was not restored after saving");
   int savedQuality=reloaded.ScreenshotQuality;
   reopened.Show();Application.DoEvents();reopened.ScreenshotQuality.Value=63;
   typeof(Form).GetMethod("ProcessDialogKey",F)!.Invoke(reopened,[Keys.Enter]);Application.DoEvents();
   if(reopened.DialogResult!=DialogResult.OK||reloaded.ScreenshotQuality!=63||new Settings(s.ConfigPath).ScreenshotQuality!=savedQuality)
       throw new Exception("Enter should apply the quality in memory and leave the INI pending");
   reloaded.Save();
   if(new Settings(s.ConfigPath).ScreenshotQuality!=63)throw new Exception("Explicit save lost the applied quality");
  });
  Check("Target action and dialog include both empty webcam-only shortcut fields",()=>{
   var s=Config("target");s.CaptureTarget="Rectangle";using var f=new MainForm(s,preview:true);f.Show();Application.DoEvents();typeof(MainForm).GetMethod("InvokeTargetAction",F)!.Invoke(f,[10]);if(s.CaptureTarget!="Webcam"||!s.Webcam)throw new Exception("Target not selected");
   using var dialog=f.CreateTargetShortcutDialog();dialog.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(f,"inputs");
   var expected=MainForm.TargetShortcutKeys.Concat(MainForm.LocalTargetShortcutKeys).Select(key=>(HotkeyBox)inputs[key]).ToHashSet();
   var shown=All(dialog).OfType<HotkeyBox>().ToArray();
   if(shown.Length!=expected.Count||!expected.SetEquals(shown)||!dialog.Contains(inputs["LocalWebcamOnlyKey"])||!dialog.Contains(inputs["WebcamOnlyKey"]))
       throw new Exception("Local or global target shortcut is missing");if(((HotkeyBox)inputs["LocalWebcamOnlyKey"]).Value!=""||((HotkeyBox)inputs["WebcamOnlyKey"]).Value!="")throw new Exception("Default key not empty");dialog.Close();
   f.BuildTargetMenu();var menu=Field<ContextMenuStrip>(f,"targetMenu");var targets=menu.Items.OfType<ToolStripMenuItem>().ToArray();
   int webcam=Array.FindIndex(targets,item=>Equals(item.Tag,"Webcam"));
   if(webcam<0||webcam+1>=targets.Length||!Equals(targets[webcam+1].Tag,"Audio")||
       !targets[webcam+1].DropDownItems.OfType<ToolStripMenuItem>().Any(item=>Equals(item.Tag,"AudioAAC")))
       throw new Exception("Webcam must precede the audio target containing AAC");
   f.ShortcutNotice=_=>{};f.CommitShortcut("WebcamOnlyKey","Alt+F20");
   s.AllowOverlappingHotkeys=false;
   var ids=new List<int>();f.RegisterHotkey=(_,id,mod,key)=>{if(id==18&&(mod&0xf)==1&&key==(uint)Keys.F20)ids.Add(id);return true;};
   typeof(MainForm).GetField("preview",F)!.SetValue(f,false);typeof(MainForm).GetMethod("RegisterKeys",F)!.Invoke(f,null);
   if(!ids.SequenceEqual(new[]{18}))throw new Exception("Webcam-only global shortcut was not registered");typeof(MainForm).GetField("preview",F)!.SetValue(f,true);s.CaptureTarget="Rectangle";var message=Message.Create(f.Handle,0x312,(IntPtr)18,IntPtr.Zero);typeof(MainForm).GetMethod("WndProc",F)!.Invoke(f,[message]);if(s.CaptureTarget!="Webcam")throw new Exception("Webcam global dispatch");f.Close();
  });
  Check("Successful completion has no automatic popup; one status click opens list; passive screenshots ignore clicks",()=>{
   var s=Config("completion");using var f=new MainForm(s,preview:true);f.Show();Application.DoEvents();
   var status=Field<Label>(f,"status");
   NotificationForm[] Notices()=>f.OwnedForms.OfType<NotificationForm>().Where(notice=>notice.Visible).ToArray();
   void Click(){typeof(Control).GetMethod("OnClick",F)!.Invoke(status,[EventArgs.Empty]);Application.DoEvents();}
   foreach(string result in new[]{"camera.mp4\nsecond.mp4","camera.mp4"})
   {
       f.RecordingCompleted(true,result);Application.DoEvents();
       if(Notices().Length!=0)throw new Exception("Automatic completion popup");
       Click();
       if(Notices().Single().LastMessage?.EndsWith(result,StringComparison.Ordinal)!=true)
           throw new Exception("A click did not show the saved file details");
       Notices().Single().Close();
   }
   f.SetStatus("screenshot.png",showDialog:false,passive:true);Click();
   if(Notices().Length!=0||status.Cursor!=Cursors.Default)throw new Exception("Passive screenshot status is clickable");
   f.Close();
  });
  foreach(var (timing,codec,actual) in new[]{("During","AAC",false),("After","AAC",false),("During","MP3",false),("During","AAC",true)})Check("Camera-only "+timing+" "+codec+(actual?" actual camera":" synthetic camera")+": audio, pause, decode, folder and cleanup",()=>Pump(Task.Run(async()=>{
   var s=Config("record-"+timing+codec+actual);s.AudioCompressionTiming=timing;s.AudioCodec=codec;s.SystemAudio=true;s.WebcamSeparateFolder=true;s.WebcamOutputFolder=Path.Combine(s.OutputFolder,"separate");
   if(actual){var devices=await WebcamCatalog.ReadDevices(ToolPaths.Ffmpeg,CancellationToken.None);s.WebcamDevice=devices.First().Id;s.WebcamFormat=(await WebcamCatalog.Formats(ToolPaths.Ffmpeg,devices.First(),CancellationToken.None)).First(x=>x.Width==640&&x.Encoding=="mjpeg").Id;}
   AudioCaptureSession? audio=null;using var session=new WebcamOnlySession(s,actual?null:_=>new Camera(),(cfg,p)=>audio=new AudioCaptureSession(cfg,p,[WaveFormat.CreateIeeeFloatWaveFormat(48000,2)],honorInputStates:true));var completion=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,message)=>completion.TrySetResult((ok,message));session.Start();using var cts=new CancellationTokenSource();var feeder=Feed(audio!,cts.Token);
   await Task.Delay(600);session.SetAudioInput(false,false);session.SetAudioGain(false,125);session.TogglePause();await Task.Delay(350);session.TogglePause();session.SetAudioInput(false,true);await Task.Delay(600);session.Stop();cts.Cancel();await feeder;var result=await completion.Task.WaitAsync(TimeSpan.FromSeconds(35));if(!result.Item1)throw new Exception(result.Item2);
   string file=Directory.GetFiles(s.WebcamOutputFolder,"*.mp4").Single();var probe=await RecordingRecovery.Run(ToolPaths.Ffprobe,["-v","error","-show_streams","-of","json",file],CancellationToken.None);using var doc=JsonDocument.Parse(probe.Output);var streams=doc.RootElement.GetProperty("streams").EnumerateArray().ToArray();if(streams.Length!=2||streams[0].GetProperty("codec_name").GetString()!="h264"||!streams.Any(x=>x.GetProperty("codec_type").GetString()=="audio"))throw new Exception("Streams");double duration=double.Parse(streams[0].GetProperty("duration").GetString()!,System.Globalization.CultureInfo.InvariantCulture);if(duration<1||duration>1.65)throw new Exception("Paused duration "+duration);var decode=await RecordingSession.RunFfmpeg(["-v","error","-i",file,"-f","null","-"],20);if(decode.Code!=0)throw new Exception(decode.Log);if(Directory.GetFiles(s.WebcamOutputFolder).Any(x=>x.EndsWith(".mkv")||x.EndsWith(".wav")||x.EndsWith(".partial")))throw new Exception("Sources not cleaned");
  })));
  foreach(string timing in new[]{"During","After"})Check("Camera-only "+timing+": preserve a late name collision and publish complete video and audio",()=>Pump(Task.Run(async()=>
  {
   var s=Config("commit-"+timing);s.AudioCompressionTiming=timing;s.SystemAudio=true;
   AudioCaptureSession? audio=null;
   using var session=new WebcamOnlySession(s,_=>new Camera(),(cfg,p)=>audio=new AudioCaptureSession(cfg,p,[WaveFormat.CreateIeeeFloatWaveFormat(48000,2)],honorInputStates:true));
   var completed=new TaskCompletionSource<(bool Ok,string Path)>(TaskCreationOptions.RunContinuationsAsynchronously);
   session.Completed+=(ok,path)=>completed.TrySetResult((ok,path));session.Start();
   using var input=new CancellationTokenSource();var feeder=Feed(audio!,input.Token);
   string taken=Field<WebcamRecording>(session,"camera").OutputPath;
   try
   {
    await Task.Delay(650);
    using(var existing=new FileStream(taken,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.Read))
    {
     existing.Write("existing destination"u8);existing.Flush();
     session.Stop();
     var result=await completed.Task.WaitAsync(TimeSpan.FromSeconds(25));
     string path=result.Path.Split('\n')[0];
     existing.Position=0;using var reader=new StreamReader(existing,leaveOpen:true);
     if(!result.Ok||path==taken||reader.ReadToEnd()!="existing destination")throw new Exception("Final name collision: "+result.Path);
     var probe=await RecordingRecovery.Run(ToolPaths.Ffprobe,["-v","error","-show_entries","stream=codec_type","-of","csv=p=0",path],CancellationToken.None);
     if(probe.Code!=0||!probe.Output.Contains("video")||!probe.Output.Contains("audio"))throw new Exception("Missing output track");
     if(Directory.GetFiles(s.OutputFolder).Any(file=>file.Contains(".partial")||file.Contains(".source.")))throw new Exception("Temporary outputs remain");
    }
   }
   finally{input.Cancel();await feeder;}
  })));
  Check("Camera-only no audio stays video-only; input failure completes with playable video",()=>Pump(Task.Run(async()=>{
   foreach(bool fail in new[]{false,true}){var s=Config("video-only-"+fail);using var session=new WebcamOnlySession(s,_=>new Camera(fail?22:int.MaxValue),(cfg,p)=>new AudioCaptureSession(cfg,p,Array.Empty<WaveFormat>()));var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,t)=>done.TrySetResult((ok,t));session.Start();if(!fail){await Task.Delay(800);session.Stop();}var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(20));if(result.Item1==fail)throw new Exception("Unexpected completion "+result.Item2);var file=Directory.GetFiles(s.OutputFolder,"*.mp4").Single();var p=await RecordingRecovery.Run(ToolPaths.Ffprobe,["-v","error","-show_streams","-of","json",file],CancellationToken.None);using var doc=JsonDocument.Parse(p.Output);if(doc.RootElement.GetProperty("streams").GetArrayLength()!=1)throw new Exception("Unexpected audio");}
  })));
 }
 static async Task Feed(AudioCaptureSession audio,CancellationToken token){var time=Stopwatch.StartNew();int packet=0;while(!token.IsCancellationRequested){byte[] b=new byte[480*8];for(int n=0;n<480;n++){float v=(float)(.1*Math.Sin(2*Math.PI*440*(packet*480+n)/48000));BitConverter.TryWriteBytes(b.AsSpan(n*8,4),v);BitConverter.TryWriteBytes(b.AsSpan(n*8+4,4),v);}audio.FeedForTest(0,b);packet++;double delay=packet*10-time.Elapsed.TotalMilliseconds;if(delay>0)try{await Task.Delay(TimeSpan.FromMilliseconds(delay),token);}catch(OperationCanceledException){break;}}}
 sealed class Camera(int failAfter=int.MaxValue):IWebcamFrames{int frame;public int Width=>64;public int Height=>48;public int Fps=>30;public async Task Read(byte[] p,CancellationToken token){await Task.Delay(33,token);if(frame++>=failAfter)throw new IOException("simulated disconnect");for(int i=0;i<p.Length;i+=4){p[i]=(byte)frame;p[i+1]=(byte)(i/4);p[i+2]=125;p[i+3]=255;}}public void Dispose(){}}
}
