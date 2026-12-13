using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class WebcamPreviewTests
{
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,F)!.GetValue(o)!;
 static void Set(object o,string n,object value)=>o.GetType().GetField(n,F)!.SetValue(o,value);
 static void Call(object o,string n)=>o.GetType().GetMethod(n,F)!.Invoke(o,null);
 static void Pump(int ms){var until=Environment.TickCount64+ms;while(Environment.TickCount64<until){Application.DoEvents();Thread.Sleep(5);}}
 static void Wait(Func<bool> ready,int seconds=20){var until=DateTime.UtcNow.AddSeconds(seconds);while(!ready()&&DateTime.UtcNow<until)Pump(10);if(!ready())throw new TimeoutException("Preview test timed out");}
 static IEnumerable<Control> All(Control c){foreach(Control k in c.Controls){yield return k;foreach(var a in All(k))yield return a;}}
 internal static void Run(string root)
 {
  Directory.CreateDirectory(root);var results=new List<object>();
  void Check(string name,Action action){try{L.Load("ko-KR");action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"webcam-preview-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
  Check("Same device/format does not reopen; reverting size cancels stale timer",()=>{
   using var x=new Fixture(root,"same");x.Streams[0].Emit(40);Wait(()=>x.Canvas.HasFrame);var first=x.Streams[0];Call(x.Form,"StartWebcamPreview");if(x.Streams.Count!=1)throw new Exception("Same key reopened");x.Form.WebcamScale.Value=150;if(!x.Timer.Enabled)throw new Exception("Change not queued");x.Form.WebcamScale.Value=100;if(x.Timer.Enabled)throw new Exception("Stale timer");Call(x.Form,"ApplyPendingWebcamFormat");Pump(450);if(x.Streams.Count!=1||first.Disposed)throw new Exception("Revert reopened camera");
  });
  Check("Slider and canvas dragging defer reopening until release; one final format",()=>{
   using var x=new Fixture(root,"drag");x.Streams[0].Emit(40);Wait(()=>x.Canvas.HasFrame);x.Form.WebcamScale.Capture=true;x.Form.WebcamScale.Value=150;Call(x.Form,"ApplyPendingWebcamFormat");Pump(420);if(x.Streams.Count!=1)throw new Exception("Reopened during slider drag");x.Form.WebcamScale.Capture=false;Call(x.Form,"ApplyPendingWebcamFormat");Wait(()=>x.Streams.Count==2);x.Streams[1].Emit(80);Wait(()=>x.Pixel()==80);Pump(450);if(x.Streams.Count!=2)throw new Exception("Repeated after release");
   typeof(WebcamCanvas).GetMethod("OnMouseDown",F)!.Invoke(x.Canvas,[new MouseEventArgs(MouseButtons.Left,1,x.Canvas.Width/2,x.Canvas.Height/2,0)]);if(!x.Canvas.Interacting)throw new Exception("Canvas drag not started");x.Form.WebcamScale.Value=100;Call(x.Form,"ApplyPendingWebcamFormat");Pump(400);if(x.Streams.Count!=2)throw new Exception("Reopened during canvas drag");typeof(WebcamCanvas).GetMethod("OnMouseUp",F)!.Invoke(x.Canvas,[new MouseEventArgs(MouseButtons.Left,1,0,0,0)]);Call(x.Form,"ApplyPendingWebcamFormat");Wait(()=>x.Streams.Count==3);if(x.Streams.Last().Format.Width!=640)throw new Exception("Final selection wrong");
  });
  Check("Slow release retains last frame; stale callbacks ignored; first new frame replaces it",()=>{
   using var x=new Fixture(root,"retain");x.Streams[0].Emit(50);Wait(()=>x.Pixel()==50);x.Streams[0].Hold=true;x.Form.WebcamScale.Value=150;Call(x.Form,"ApplyPendingWebcamFormat");if(!x.Canvas.HasFrame||x.Canvas.Status!=""||x.Streams.Count!=1)throw new Exception("Frame cleared while releasing");x.Streams[0].Emit(200);Pump(40);if(x.Pixel()!=50)throw new Exception("Old callback accepted");Call(x.Form,"StartWebcamPreview");x.Streams[0].Release();Wait(()=>x.Streams.Count==2);if(x.Pixel()!=50||x.Canvas.Status!="")throw new Exception("Frame not retained before new input");x.Streams[1].Emit(90);Wait(()=>x.Pixel()==90);x.Streams[0].Emit(220);Pump(30);if(x.Pixel()!=90||x.Streams.Count!=2)throw new Exception("Generation guard");
  });
  Check("Size changes while release pending open only latest requested format; closing tab cancels pending",()=>{
   using var x=new Fixture(root,"pending");x.Streams[0].Emit(50);Wait(()=>x.Canvas.HasFrame);x.Streams[0].Hold=true;x.Form.WebcamScale.Value=150;Call(x.Form,"ApplyPendingWebcamFormat");x.Form.WebcamScale.Value=100;x.Streams[0].Release();Wait(()=>x.Streams.Count==2);if(x.Streams.Last().Format.Width!=640)throw new Exception("Outdated input opened");Pump(450);if(x.Streams.Count!=2)throw new Exception("Pending format opened twice");x.Streams[1].Hold=true;x.Form.WebcamScale.Value=150;Call(x.Form,"ApplyPendingWebcamFormat");x.Form.Tabs.SelectedIndex=0;x.Streams[1].Release();Pump(150);if(x.Streams.Count!=2||x.Canvas.HasFrame)throw new Exception("Tab cancellation opened a source");
  });
  Check("Input failure remains visible and permits retry for same format",()=>{
   using var x=new Fixture(root,"failure");x.Streams[0].Emit(10);Wait(()=>x.Canvas.HasFrame);x.Streams[0].Error("test disconnect");Wait(()=>x.Canvas.Status==L.T("webcam.previewFailed"));Call(x.Form,"StartWebcamPreview");Wait(()=>x.Streams.Count==2);x.Streams[1].Emit(80);Wait(()=>x.Pixel()==80);if(x.Canvas.Status!=""||Field<Label>(x.Form,"webcamStatus").Text!="")throw new Exception("Failure not cleared on successful retry");
  });
  foreach(string lang in new[]{"ko-KR","en-US"})Check(lang+": aligned effect controls and full buttons at scroll bottom",()=>{
   L.Load(lang);using var x=new Fixture(root,"buttons-"+lang);x.Form.Height=550;x.Form.Pages[4].AutoScrollPosition=new Point(0,int.MaxValue);Pump(20);
   foreach(var (name,sliderName) in new[]{("blurEffectArea","webcamBlurSlider"),("mosaicEffectArea","webcamMosaicSlider")}){var b=All(x.Form).OfType<Button>().Single(b=>b.Name==name);var slider=b.Parent!.Controls.OfType<TrackBar>().Single(t=>t.Name==sliderName);if(slider.Top-b.Top!=9||b.Top<0||b.Bottom>b.Parent.ClientSize.Height)throw new Exception("Button offset/clipping");var local=x.Form.Pages[4].PointToClient(b.PointToScreen(Point.Empty));if(local.Y<0||local.Y+b.Height>x.Form.Pages[4].ClientSize.Height)throw new Exception("Bottom scroll does not expose full button");}
   using var image=new Bitmap(x.Form.Width,x.Form.Height);x.Form.DrawToBitmap(image,new(Point.Empty,x.Form.Size));image.Save(Path.Combine(root,lang+"-effects.png"));
  });
  Check("Actual camera: no reopening during drag or same-format edits; smooth format transition",()=>{
   var s=new Settings(Path.Combine(root,"actual.ini")){WebcamSize=100,WebcamHeightSize=100};using var form=new EncoderSettingsForm(s);int opened=0,latestFrames=0;form.WebcamPreviewFactory=(exe,device,format,frame,error)=>{int generation=++opened;Interlocked.Exchange(ref latestFrames,0);return new WebcamPreviewStream(exe,device,format,bytes=>{if(generation==opened)Interlocked.Increment(ref latestFrames);frame(bytes);},error);};form.Show();form.Tabs.SelectedIndex=2;var c=Field<WebcamCanvas>(form,"webcamCanvas");Wait(()=>form.WebcamFormatList.Enabled&&form.WebcamFormatList.Items.Count>1&&c.HasFrame&&c.Status=="",30);int baseline=opened;
   form.WebcamScale.Value=150;form.WebcamScale.Value=100;Pump(500);if(opened!=baseline)throw new Exception("Real camera reopened on reverted selection");form.WebcamScale.Capture=true;form.WebcamScale.Value=150;Pump(600);if(opened!=baseline||!c.HasFrame||c.Status!="")throw new Exception("Real camera changed during drag");form.WebcamScale.Capture=false;Call(form,"ApplyPendingWebcamFormat");Wait(()=>opened==baseline+1&&Volatile.Read(ref latestFrames)>0&&c.HasFrame&&c.Status=="",30);Pump(200);form.WebcamScale.Value=145;form.WebcamScale.Value=150;Pump(500);if(opened!=baseline+1||c.Status!="")throw new Exception("Real input repeatedly opened or failed");File.WriteAllText(Path.Combine(root,"actual-preview.json"),JsonSerializer.Serialize(new{opened,selected=form.WebcamAutoFormat.Text}));form.Close();
  });
  Check("Actual camera: crop uses the source size and clearing it restores scaled preview",()=>{
   var s=new Settings(Path.Combine(root,"actual-crop.ini"));using var form=new EncoderSettingsForm(s);
   form.Show();form.Tabs.SelectedIndex=2;var canvas=Field<WebcamCanvas>(form,"webcamCanvas");
   Wait(()=>form.WebcamFormatList.Enabled&&form.WebcamFormatList.Items.Count>1&&canvas.HasFrame&&canvas.Status=="",30);
   var format=form.WebcamFormatList.Items.OfType<WebcamFormat>().First(f=>f.Width>WebcamPreviewStream.Width);
   form.WebcamFormatList.SelectedItem=format;
   var set=typeof(EncoderSettingsForm).GetMethod("SetWebcamCrop",F)!;
   set.Invoke(form,[new RectangleF(.25f,.25f,.25f,.25f)]);
   Wait(()=>Field<int>(canvas,"rawWidth")==format.Width&&Field<int>(canvas,"rawHeight")==format.Height&&canvas.Status=="",30);
   using(var full=canvas.Snapshot())
    if(full?.Size!=new Size(format.Width,format.Height))throw new Exception("The editor lost the full source frame");
   set.Invoke(form,[new RectangleF(0,0,1,1)]);
   Wait(()=>Field<int>(canvas,"rawWidth")==WebcamPreviewStream.Width&&canvas.Status=="",30);
   form.Close();
  });
 }
 sealed class Fixture:IDisposable
 {
  internal readonly EncoderSettingsForm Form;internal readonly List<Preview> Streams=new();internal readonly WebcamCanvas Canvas;internal System.Windows.Forms.Timer Timer=>Field<System.Windows.Forms.Timer>(Form,"webcamAutoTimer");
  internal Fixture(string root,string name){var s=new Settings(Path.Combine(root,name+".ini")){WebcamSize=100,WebcamHeightSize=100};Form=new(s);Canvas=Field<WebcamCanvas>(Form,"webcamCanvas");Set(Form,"webcamLoaded",true);Set(Form,"webcamLoading",true);Form.WebcamDeviceList.Items.Add(new WebcamDevice("test-camera","Test camera"));Form.WebcamDeviceList.SelectedIndex=0;Form.WebcamFormatList.Items.Add("Auto");Form.WebcamFormatList.Items.Add(new WebcamFormat("vcodec","mjpeg",640,360,"30"));Form.WebcamFormatList.Items.Add(new WebcamFormat("vcodec","mjpeg",1280,720,"30"));Form.WebcamFormatList.SelectedIndex=0;Set(Form,"webcamFormatsReady",true);Set(Form,"webcamLoading",false);Form.WebcamPreviewFactory=(exe,device,format,frame,error)=>{var preview=new Preview(format!,frame,error);Streams.Add(preview);return preview;};Form.Show();Form.Tabs.SelectedIndex=2;Pump(15);if(Streams.Count!=1)throw new Exception("Initial source count "+Streams.Count);}
  internal int Pixel(){using var image=Canvas.Snapshot();return image?.GetPixel(0,0).B??-1;}
  public void Dispose(){foreach(var stream in Streams)stream.Release();Form.Close();Form.Dispose();Pump(10);}
 }
 sealed class Preview(WebcamFormat format,Action<byte[]> frame,Action<string> error):IWebcamPreview
 {
  readonly TaskCompletionSource done=new(TaskCreationOptions.RunContinuationsAsynchronously);internal bool Hold,Disposed;internal WebcamFormat Format=>format;public Task Completion=>done.Task;
  internal void Emit(byte value){int h=Math.Max(2,((int)Math.Round(480.0*format.Height/format.Width)+1)/2*2);var pixels=new byte[480*h*4];for(int i=0;i<pixels.Length;i+=4){pixels[i]=value;pixels[i+3]=255;}frame(pixels);}internal void Error(string text)=>error(text);internal void Release()=>done.TrySetResult();public void Dispose(){Disposed=true;if(!Hold)Release();}
 }
}
