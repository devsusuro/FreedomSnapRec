using System.Reflection;
using System.Text.Json;
using System.Diagnostics;
namespace FreedomSnapRec;
internal static class WebcamCropTests
{
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,F)!.GetValue(o)!;
 static T Property<T>(object o,string n)=>(T)o.GetType().GetProperty(n,F)!.GetValue(o)!;
 static IEnumerable<Control> All(Control c){foreach(Control k in c.Controls){yield return k;foreach(var a in All(k))yield return a;}}
 static void Wait(Func<bool> ready,int seconds=25){var end=DateTime.UtcNow.AddSeconds(seconds);while(!ready()&&DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(10);}if(!ready())throw new TimeoutException();}
 internal static void Run(string root)
 {
  Directory.CreateDirectory(root);var results=new List<object>();
  void Check(string name,Action action){try{L.Load("ko-KR");action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"webcam-crop-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
  Settings Config(string n)=>new(Path.Combine(root,n+".ini")){OutputFolder=Path.Combine(root,n),Webcam=true,WebcamSaveMode="Separate",SystemAudio=false,Microphone=false};
  Check("830 default / old saved height and one-axis size migrate / crop and independent sizes roundtrip",()=>{
   var s=Config("defaults");if(s.SettingsWindowHeight!=830||!s.WebcamKeepAspect||s.WebcamHeightSize!=30||s.WebcamCropRegion!=new RectangleF(0,0,1,1))throw new Exception("Defaults");
   var path=Path.Combine(root,"legacy.ini");File.WriteAllText(path,"[Recorder]\nSettingsWindowHeight=555\nWebcamSize=45\n");var legacy=new Settings(path);if(legacy.SettingsWindowHeight!=555||legacy.WebcamHeightSize!=45)throw new Exception("Migration");
   s.WebcamSize=45;s.WebcamHeightSize=70;s.WebcamKeepAspect=false;s.WebcamCropRegion=new(.2f,.25f,.4f,.5f);s.Save();if(WebcamOptions.From(new Settings(s.ConfigPath))!=WebcamOptions.From(s))throw new Exception("Roundtrip");
  });
  Check("Auto format covers both dimensions, minimum pixels, FPS tie, deterministic fallback",()=>{
   WebcamFormat M(int w,int h,string fps="30")=>new("vcodec","mjpeg",w,h,fps);
   WebcamFormat[] formats=[M(1280,720),M(640,480,"15"),M(960,540),M(640,480),M(320,240)];
   if(WebcamFormatSelection.Choose(formats,new(600,400),30)!=M(640,480)||WebcamFormatSelection.Choose(formats,new(600,490),30)!=M(960,540)||WebcamFormatSelection.Choose(formats,new(3000,2000),30)!=M(1280,720))throw new Exception("Selection");
   var s=Config("selection");s.Area=new(0,0,1200,800);s.WebcamSize=50;s.WebcamHeightSize=100;s.WebcamKeepAspect=false;var chosen=WebcamFormatSelection.Resolve(formats,s);s.WebcamCropRegion=new(.3f,.3f,.1f,.1f);if(WebcamFormatSelection.Resolve(formats,s)!=chosen)throw new Exception("Crop affected input selection");
  });
  Check("Crop fills existing display rectangle while source snapshot stays full-frame",()=>{
   using var c=new WebcamCanvas{Size=new(500,400),Percent=80,HeightPercent=80,ViewportAspect=4.0/3};c.CreateControl();byte[] data=new byte[80*60*4];for(int y=0;y<60;y++)for(int x=0;x<80;x++){int i=(y*80+x)*4;data[i+1]=x>=40?(byte)255:(byte)0;data[i+2]=x<40?(byte)255:(byte)0;data[i+3]=255;}c.SetFrame(data,80,60);var before=Property<Rectangle>(c,"CameraBounds");c.CropRegion=new(.5f,0,.5f,1);using var image=new Bitmap(c.Width,c.Height);c.DrawToBitmap(image,c.ClientRectangle);var area=Property<Rectangle>(c,"CameraBounds");if(area!=before)throw new Exception("Crop changed display size");var sample=image.GetPixel(area.Left+area.Width/3,area.Top+area.Height/2);if(sample.G<240||sample.R>10)throw new Exception("Crop not rendered "+sample);using var raw=c.Snapshot()!;if(raw.Width!=80||raw.GetPixel(10,20).R<240)throw new Exception("Crop damaged selector source");image.Save(Path.Combine(root,"crop-proof.png"));
  });
  foreach(string code in new[]{"ko-KR","en-US"})Check(code+": fixed settings width, flexible preview, compact rows, crop dialog, dimensions, auto label and Save",()=>{
   L.Load(code);var s=Config("ui-"+code);s.Language=code;using var f=new EncoderSettingsForm(s);f.Show();f.Tabs.SelectedIndex=2;Wait(()=>f.WebcamFormatList.Enabled&&f.WebcamFormatList.Items.Count>1);var canvas=Field<WebcamCanvas>(f,"webcamCanvas");try{Wait(()=>Field<Bitmap?>(canvas,"image") is not null&&canvas.Status=="");}catch(Exception error){throw new Exception("Preview status: "+canvas.Status+" / "+Field<Label>(f,"webcamStatus").Text,error);}
   int left=f.Pages[4].Width,preview=canvas.Width;f.Width+=110;Application.DoEvents();if(f.Pages[4].Width!=left||canvas.Width<=preview)throw new Exception("Left panel changed on expansion");f.Width-=180;Application.DoEvents();if(f.Pages[4].Width!=left||canvas.Width>=preview)throw new Exception("Preview did not shrink");
   var folder=f.WebcamFolder.Parent!;var help=folder.Controls.OfType<Button>().Single(b=>b.Text=="?");if(help.Right>f.Pages[4].ClientSize.Width-f.Pages[4].Padding.Horizontal)throw new Exception("Folder help clipped");
   if(f.WebcamFormatList.Width!=240||f.WebcamFormatList.Left>=180||f.WebcamDeviceList.Left>=180)throw new Exception("Format width/left alignment");
   foreach(var n in new[]{"blurEffectArea","mosaicEffectArea"}){var button=All(f).OfType<Button>().Single(b=>b.Name==n);var slider=button.Parent!.Controls.OfType<TrackBar>().Single(t=>t.Name==(button.Name=="blurEffectArea"?"webcamBlurSlider":"webcamMosaicSlider"));if(slider.Top-button.Top!=9||slider.Right>button.Left)throw new Exception("Effect spacing/centering");}
   if(f.WebcamAutoFormat.Text.Length==0)throw new Exception("Auto selection is not shown");var expected=(WebcamFormat)typeof(EncoderSettingsForm).GetMethod("ResolvedWebcamFormat",F)!.Invoke(f,null)!;if(f.WebcamAutoFormat.Text!=expected.ToString())throw new Exception("Auto label mismatch");
   f.WebcamScale.Value=45;if(f.WebcamHeightScale.Value!=45)throw new Exception("Linked size");f.WebcamKeepAspect.Checked=false;f.WebcamHeightScale.Value=65;if(f.WebcamScale.Value!=45)throw new Exception("Independent size");
   var crop=All(f).OfType<Button>().Single(b=>b.Name=="webcamCropArea");int crops=0;using(var timer=new System.Windows.Forms.Timer{Interval=30}){timer.Tick+=(sender,e)=>{var picker=Application.OpenForms.OfType<WebcamEffectRegionForm>().FirstOrDefault();if(picker is null)return;crops++;typeof(WebcamEffectRegionForm).GetField("selected",F)!.SetValue(picker,new RectangleF(.2f,.2f,.5f,.6f));picker.DialogResult=DialogResult.OK;picker.Close();};timer.Start();crop.PerformClick();timer.Stop();}if(crops!=1||f.ReadWebcamOptions().CropRegion!=new RectangleF(.2f,.2f,.5f,.6f))throw new Exception("Crop dialog result");
   f.Pages[4].ScrollControlIntoView(crop.Parent!);using(var bitmap=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bitmap,new(Point.Empty,f.Size));bitmap.Save(Path.Combine(root,"settings-"+code+".png"));}
   f.SaveValues();if(new Settings(s.ConfigPath).WebcamSize==45)throw new Exception("Webcam options were written before an explicit save");
   s.Save();var saved=new Settings(s.ConfigPath);if(saved.WebcamSize!=45||saved.WebcamHeightSize!=65||saved.WebcamKeepAspect||saved.WebcamCropRegion!=new RectangleF(.2f,.2f,.5f,.6f)||saved.WebcamFormat!="")throw new Exception("UI values not saved");
  });
  Check("Free edge resize changes only width; keep-aspect resize keeps source ratio",()=>{
   using var c=new WebcamCanvas{Size=new(600,450),Percent=40,HeightPercent=60,KeepAspect=false};c.CreateControl();c.SetFrame(new byte[80*60*4],80,60);var r=Property<Rectangle>(c,"CameraBounds");var p=new Point(r.Left,r.Top+r.Height/2);void Mouse(string n,Point xy)=>typeof(WebcamCanvas).GetMethod(n,F)!.Invoke(c,[new MouseEventArgs(MouseButtons.Left,1,xy.X,xy.Y,0)]);Mouse("OnMouseDown",p);Mouse("OnMouseMove",new Point(p.X-30,p.Y));Mouse("OnMouseUp",new Point(p.X-30,p.Y));if(c.Percent<=40||c.HeightPercent!=60)throw new Exception("Independent drag");c.KeepAspect=true;c.Percent=50;r=Property<Rectangle>(c,"CameraBounds");if(Math.Abs((double)r.Width/r.Height-4.0/3)>.02)throw new Exception("Locked ratio");
  });
  Check("Actual webcam auto resolution is used by recorded stream, not crop size",()=>{
   var s=Config("record-auto");Directory.CreateDirectory(s.OutputFolder);s.Area=new(0,0,1200,800);s.WebcamSize=50;s.WebcamHeightSize=50;s.WebcamCropRegion=new(.2f,.2f,.2f,.2f);
   var devices=WebcamCatalog.ReadDevices(ToolPaths.Ffmpeg,CancellationToken.None).GetAwaiter().GetResult();s.WebcamDevice=devices.First().Id;var formats=WebcamCatalog.Formats(ToolPaths.Ffmpeg,devices.First(),CancellationToken.None).GetAwaiter().GetResult();var expected=WebcamFormatSelection.Resolve(formats,s)!;
   using var name=CaptureFileNames.ReserveRecording(s,".mp4");
   using var camera=WebcamRecording.Prepare(s,name.Stem)!;var clock=Stopwatch.StartNew();camera.Begin(()=>clock.Elapsed);var wait=Task.Delay(900);Wait(()=>wait.IsCompleted);clock.Stop();var end=camera.StopAsync();Wait(()=>end.IsCompleted,40);var result=end.GetAwaiter().GetResult();if(result.Error is not null)throw new Exception(result.Error);var probe=Task.Run(()=>RecordingRecovery.Run(ToolPaths.Ffprobe,["-v","error","-show_streams","-of","json",result.Path!],CancellationToken.None)).GetAwaiter().GetResult();using var doc=JsonDocument.Parse(probe.Output);var video=doc.RootElement.GetProperty("streams")[0];if(video.GetProperty("width").GetInt32()!=expected.Width||video.GetProperty("height").GetInt32()!=expected.Height)throw new Exception("Recorded dimensions do not match automatic selection");
   File.WriteAllText(Path.Combine(root,"actual-auto.json"),JsonSerializer.Serialize(new{selected=expected.ToString(),video=result.Path}));
  });
 }
}
