using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class WebcamCatalogTests
{
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
 delegate bool EnumCallback(IntPtr window,IntPtr value);
 [DllImport("user32.dll")]static extern bool EnumThreadWindows(uint thread,EnumCallback callback,IntPtr value);
 [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint relation);
 [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,uint message,IntPtr w,IntPtr l);
 static void Pump(Task task,int seconds=30){var until=DateTime.UtcNow.AddSeconds(seconds);while(!task.IsCompleted&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}if(!task.IsCompleted)throw new TimeoutException();task.GetAwaiter().GetResult();}
 static void Wait(Func<bool> ready,int seconds=20){var until=DateTime.UtcNow.AddSeconds(seconds);while(!ready()&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}if(!ready())throw new TimeoutException();}
 static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,F)!.GetValue(o)!;
 static void Set(object o,string n,object value)=>o.GetType().GetField(n,F)!.SetValue(o,value);
 internal static void Run(string root)
 {
  Directory.CreateDirectory(root);var results=new List<object>();
  void Check(string name,Action run){try{L.Load("ko-KR");run();results.Add(new{name,passed=true});}catch(Exception error){results.Add(new{name,passed=false,error=error.ToString()});}File.WriteAllText(Path.Combine(root,"webcam-catalog-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
  Check("Concurrent lookups share one query and return caller-owned arrays",()=>Pump(Task.Run(async()=>{
   var cache=new WebcamMetadataCache();int loads=0;var done=new TaskCompletionSource<WebcamDevice[]>(TaskCreationOptions.RunContinuationsAsynchronously);Task<WebcamDevice[]> Load(){Interlocked.Increment(ref loads);return done.Task;}var all=Enumerable.Range(0,20).Select(_=>cache.Devices("tool",Load,CancellationToken.None)).ToArray();await Task.Delay(30);done.SetResult([new("one","camera")]);var got=await Task.WhenAll(all);if(loads!=1||got.Any(x=>x[0].Id!="one"))throw new Exception("Not coalesced");got[0][0]=new("changed","changed");if((await cache.Devices("tool",Load,CancellationToken.None))[0].Id!="one")throw new Exception("Shared array escaped");
  })));
  Check("Failed and empty lookups retry, device/tool keys stay separate",()=>Pump(Task.Run(async()=>{
   var cache=new WebcamMetadataCache();int loads=0;Task<WebcamDevice[]> Fail(){loads++;return Task.FromException<WebcamDevice[]>(new IOException("probe failure"));}try{await cache.Devices("bad",Fail,CancellationToken.None);}catch(IOException){}var data=await cache.Devices("bad",()=>{loads++;return Task.FromResult(new[]{new WebcamDevice("ok","ok")});},CancellationToken.None);if(loads!=2||data.Length!=1)throw new Exception("Failure cached");int empty=0;Task<WebcamDevice[]> Empty(){empty++;return Task.FromResult(Array.Empty<WebcamDevice>());}await cache.Devices("empty",Empty,CancellationToken.None);await cache.Devices("empty",Empty,CancellationToken.None);if(empty!=2)throw new Exception("Empty cached");int formats=0;Task<WebcamFormat[]> Format(){formats++;return Task.FromResult(new[]{new WebcamFormat("vcodec","mjpeg",640,480,"30")});}foreach(string key in new[]{"tool1|cam1","tool1|cam2","tool2|cam1","tool1|cam1"})await cache.Formats(key,Format,CancellationToken.None);if(formats!=3)throw new Exception("Bad keys");
  })));
  Check("Canceling one caller leaves shared query usable; invalidation cannot revive stale results",()=>Pump(Task.Run(async()=>{
   var cache=new WebcamMetadataCache();var old=new TaskCompletionSource<WebcamDevice[]>(TaskCreationOptions.RunContinuationsAsynchronously);using var cancel=new CancellationTokenSource();var first=cache.Devices("x",()=>old.Task,cancel.Token);var waiter=cache.Devices("x",()=>throw new Exception("duplicate"),CancellationToken.None);cancel.Cancel();try{await first;throw new Exception("Cancel ignored");}catch(OperationCanceledException){}cache.Invalidate();var current=await cache.Devices("x",()=>Task.FromResult(new[]{new WebcamDevice("new","new")}),CancellationToken.None);old.SetResult([new("old","old")]);if((await waiter)[0].Id!="old"||(await cache.Devices("x",()=>throw new Exception("lost new"),CancellationToken.None))[0].Id!="new")throw new Exception("Invalidation race");
  })));
  Check("Actual metadata cold/warm timings and warm recording input avoids repeated listing",()=>Pump(Task.Run(async()=>{
   WebcamCatalog.Invalidate();int d=WebcamCatalog.DeviceQueries,f=WebcamCatalog.FormatQueries;var clock=Stopwatch.StartNew();string exe=ToolPaths.Ffmpeg;var devices=await WebcamCatalog.ReadDevices(exe,CancellationToken.None);var camera=devices.First();var formats=await WebcamCatalog.Formats(exe,camera,CancellationToken.None);double cold=clock.Elapsed.TotalMilliseconds;clock.Restart();for(int i=0;i<20;i++){await WebcamCatalog.ReadDevices(exe,CancellationToken.None);await WebcamCatalog.Formats(exe,camera,CancellationToken.None);}double warm=clock.Elapsed.TotalMilliseconds/20;
   if(WebcamCatalog.DeviceQueries-d!=1||WebcamCatalog.FormatQueries-f!=1)throw new Exception("Warm lists queried FFmpeg again");var s=new Settings(Path.Combine(root,"input.ini")){WebcamDevice=camera.Id,WebcamFormat=formats.First(x=>x.Width==640&&x.Encoding=="mjpeg").Id};clock.Restart();using(var input=new WebcamRawFrames(s)){await input.Read(new byte[input.Width*input.Height*4],CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(12));}double firstFrame=clock.Elapsed.TotalMilliseconds;if(WebcamCatalog.DeviceQueries-d!=1||WebcamCatalog.FormatQueries-f!=1)throw new Exception("Recording input bypassed cache");
   File.WriteAllText(Path.Combine(root,"lookup-timing.json"),JsonSerializer.Serialize(new{coldLookupMs=cold,warmLookupMs=warm,cameraOpenAndFirstFrameMs=firstFrame,deviceQueries=WebcamCatalog.DeviceQueries-d,formatQueries=WebcamCatalog.FormatQueries-f,camera},new JsonSerializerOptions{WriteIndented=true}));await Task.Delay(150);
  })));
  Check("Device notifications refresh the list after debounce and keep the selected preview",()=>{
   WebcamCatalog.Invalidate();var devices=WebcamCatalog.ReadDevices(ToolPaths.Ffmpeg,CancellationToken.None).GetAwaiter().GetResult();
   string identity="initial";int opens=0;var preview=new Fake();
   var settings=new Settings(Path.Combine(root,"notification.ini")){WebcamDevice=devices.First().Id};
   using var form=new EncoderSettingsForm(settings);
   form.CameraDeviceIdentity=()=>identity;form.CameraSettingsProbe=_=>false;
   form.WebcamPreviewFactory=(_,_,format,frame,_)=>{
    opens++;var size=WebcamPreviewStream.OutputSize(format,false);
    frame(new byte[size.Width*size.Height*4]);return preview;
   };
   form.Show();form.Tabs.SelectedIndex=2;
   var canvas=Field<WebcamCanvas>(form,"webcamCanvas");
   Wait(()=>canvas.HasFrame);
   int initialQueries=WebcamCatalog.DeviceQueries;
   void Notify(){if(!PostMessage(form.Handle,0x219,(IntPtr)7,IntPtr.Zero))throw new Exception("Could not post device notification");}
   Notify();
   var debounce=Stopwatch.StartNew();Wait(()=>debounce.ElapsedMilliseconds>=650);
   if(WebcamCatalog.DeviceQueries!=initialQueries||opens!=1)throw new Exception("Unchanged device identity refreshed preview");
   identity="changed";Notify();
   Wait(()=>Field<string>(form,"cameraDeviceSignature")==identity);
   if(WebcamCatalog.DeviceQueries!=initialQueries+1||!form.WebcamDeviceList.Items.OfType<WebcamDevice>().SequenceEqual(devices)||
      (form.WebcamDeviceList.SelectedItem as WebcamDevice)?.Id!=settings.WebcamDevice||
      !canvas.HasFrame||opens!=1||preview.Disposed)throw new Exception("Changed device identity did not refresh the list and keep the selected preview");
   form.Close();
  });
  Check("Real driver property pages detected and native settings dialog opens/closes without applying changes",()=>{
   var camera=WebcamCatalog.ReadDevices(ToolPaths.Ffmpeg,CancellationToken.None).GetAwaiter().GetResult().First();var ids=WebcamCameraSettings.Pages(camera);if(ids.Length==0||!WebcamCameraSettings.Supported(camera))throw new Exception("Expected camera property pages");if(WebcamCameraSettings.Supported(new("missing-device","missing")))throw new Exception("Missing device supported");
   using var owner=new Form{Text="Camera properties test",Size=new(400,250)};owner.Show();int closed=0;uint thread=GetCurrentThreadId();using var timer=new System.Windows.Forms.Timer{Interval=100};timer.Tick+=(s,e)=>EnumThreadWindows(thread,(window,value)=>{if(GetWindow(window,4)==owner.Handle){closed++;PostMessage(window,0x10,IntPtr.Zero,IntPtr.Zero);}return true;},IntPtr.Zero);timer.Start();WebcamCameraSettings.Show(owner,camera);timer.Stop();if(closed==0)throw new Exception("Native dialog not found");owner.Close();File.WriteAllText(Path.Combine(root,"camera-property-pages.json"),JsonSerializer.Serialize(new{camera,pages=ids,closed}));
  });
  foreach(string language in new[]{"ko-KR","en-US"})Check(language+": camera settings button, keep preview during properties, format alignment",()=>{
   L.Load(language);var camera=WebcamCatalog.ReadDevices(ToolPaths.Ffmpeg,CancellationToken.None).GetAwaiter().GetResult().First();var formats=WebcamCatalog.Formats(ToolPaths.Ffmpeg,camera,CancellationToken.None).GetAwaiter().GetResult();var settings=new Settings(Path.Combine(root,language+".ini")){Language=language};using var form=new EncoderSettingsForm(settings);Set(form,"webcamLoaded",true);Set(form,"webcamLoading",true);form.WebcamDeviceList.Items.Add(camera);form.WebcamDeviceList.SelectedIndex=0;form.WebcamFormatList.Items.Add("Auto");form.WebcamFormatList.Items.AddRange(formats);form.WebcamFormatList.SelectedIndex=0;Set(form,"webcamLoading",false);Set(form,"webcamFormatsReady",true);int opens=0;var streams=new List<Fake>();form.WebcamPreviewFactory=(exe,d,f,frame,error)=>{opens++;var x=new Fake();streams.Add(x);return x;};form.CameraSettingsProbe=_=>true;int shown=0;form.CameraSettingsShow=(o,d)=>{if(o!=form||d.Id!=camera.Id||streams[0].Disposed)throw new Exception("Wrong property dialog or preview was stopped");shown++;};
   form.Show();form.Tabs.SelectedIndex=2;Application.DoEvents();typeof(EncoderSettingsForm).GetMethod("RefreshCameraSettingsButton",F)!.Invoke(form,[camera]);if(!form.CameraSettingsButton.Enabled||form.WebcamDeviceList.Width>=360||form.CameraSettingsButton.Left<form.WebcamDeviceList.Right)throw new Exception("Device row");if(Math.Abs(form.WebcamAutoFormat.Top+form.WebcamAutoFormat.Height/2-(form.WebcamFormatList.Top+form.WebcamFormatList.Height/2))>1)throw new Exception("Format vertical alignment");
   form.CameraSettingsButton.PerformClick();Wait(()=>shown==1&&opens==1);typeof(EncoderSettingsForm).GetMethod("RefreshCameraSettingsButton",F)!.Invoke(form,[null]);if(form.CameraSettingsButton.Enabled)throw new Exception("No-device button enabled");using(var bmp=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bmp,new(Point.Empty,form.Size));bmp.Save(Path.Combine(root,language+"-settings.png"));}form.Close();
  });
 }
 sealed class Fake:IWebcamPreview{internal bool Disposed;public Task Completion=>Task.CompletedTask;public void Dispose()=>Disposed=true;}
}
