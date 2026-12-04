using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class WebcamZoomTests
{
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,F)!.GetValue(o)!;
 static T Prop<T>(object o,string n)=>(T)o.GetType().GetProperty(n,F)!.GetValue(o)!;
 static IEnumerable<Control> All(Control c){foreach(Control k in c.Controls){yield return k;foreach(var a in All(k))yield return a;}}
 static void Mouse(Control c,string name,Point p,int clicks=1)=>c.GetType().GetMethod(name,F)!.Invoke(c,[new MouseEventArgs(MouseButtons.Left,clicks,p.X,p.Y,0)]);
 internal static void Run(string root)
 {
  Directory.CreateDirectory(root);var results=new List<object>();
  void Check(string name,Action action){try{L.Load("ko-KR");action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"webcam-zoom-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
  Check("150% settings roundtrip, clamp, old size and defaults retained",()=>{
   var path=Path.Combine(root,"zoom.ini");var s=new Settings(path);if(s.WebcamSize!=30||s.WebcamHeightSize!=30)throw new Exception("Defaults changed");s.WebcamSize=150;s.WebcamHeightSize=135;s.WebcamKeepAspect=false;s.Save();var read=new Settings(path);if(read.WebcamSize!=150||read.WebcamHeightSize!=135)throw new Exception("Roundtrip");File.WriteAllText(path,"[Recorder]\nWebcamSize=200\nWebcamHeightSize=180\nWebcamKeepAspect=False\n");read=new Settings(path);if(read.WebcamSize!=150||read.WebcamHeightSize!=150)throw new Exception("Clamp");
  });
  Check("Corner-adjacent side drag expands without collision, all anchors and 150% cap",()=>{
   var scene=new Rectangle(0,0,800,600);var fit=new Size(800,450);
   foreach(bool right in new[]{false,true})foreach(bool bottom in new[]{false,true}){
    var r=new Rectangle(right?480:0,bottom?420:0,320,180);var side=bottom?RectEdges.Top:RectEdges.Bottom;var result=WebcamOverlayGeometry.Resize(r,scene,fit,new Point(0,bottom?-90:90),side,true);if(result.Height<=r.Height||result.Width<=r.Width|| (right?result.Right!=r.Right:result.Left!=r.Left)||(bottom?result.Bottom!=r.Bottom:result.Top!=r.Top))throw new Exception("Pinned vertical anchor "+result);
    side=right?RectEdges.Left:RectEdges.Right;result=WebcamOverlayGeometry.Resize(r,scene,fit,new Point(right?-160:160,0),side,true);if(result.Width<=r.Width||(bottom?result.Bottom!=r.Bottom:result.Top!=r.Top))throw new Exception("Pinned horizontal anchor");
   }
   foreach(var edge in new[]{RectEdges.Left,RectEdges.Right,RectEdges.Top,RectEdges.Bottom,RectEdges.Left|RectEdges.Top,RectEdges.Right|RectEdges.Bottom}){
    var result=WebcamOverlayGeometry.Resize(new(200,150,400,225),scene,fit,new Point(edge.HasFlag(RectEdges.Left)?-3000:3000,edge.HasFlag(RectEdges.Top)?-3000:3000),edge,true);if(result.Width>1200||result.Height>675||Math.Abs((double)result.Width/result.Height-800.0/450)>.02)throw new Exception("Max/aspect");
   }
  });
  Check("Canvas drag exceeds 100%, clips scene, oversized image body can pan",()=>{
   using var c=new WebcamCanvas{Size=new(640,520),Percent=100,HeightPercent=100,ReferenceSize=new(160,90),ViewportAspect=4.0/3,X=1,Y=1};c.CreateControl();byte[] data=new byte[160*90*4];for(int i=0;i<data.Length;i+=4){data[i+1]=255;data[i+3]=255;}c.SetFrame(data,160,90);var r=Prop<Rectangle>(c,"CameraBounds");var p=new Point(r.Left+r.Width/2,r.Top);Mouse(c,"OnMouseDown",p);Mouse(c,"OnMouseMove",new(p.X,p.Y-120));Mouse(c,"OnMouseUp",new(p.X,p.Y-120));if(c.Percent<=100||c.Percent>150||c.HeightPercent!=c.Percent)throw new Exception("Zoom drag");var scene=Prop<Rectangle>(c,"Scene");using var image=new Bitmap(c.Width,c.Height);c.DrawToBitmap(image,c.ClientRectangle);if(image.GetPixel(scene.Left-2,scene.Top+scene.Height/2).ToArgb()!=c.BackColor.ToArgb())throw new Exception("Video painted outside scene");image.Save(Path.Combine(root,"zoom-clip.png"));
   float before=c.X;p=new(scene.Left+scene.Width/2,scene.Top+scene.Height/2);Mouse(c,"OnMouseDown",p);Mouse(c,"OnMouseMove",new(p.X+20,p.Y));Mouse(c,"OnMouseUp",new(p.X+20,p.Y));if(c.X==before)throw new Exception("Oversize cannot pan");
  });
  foreach(string lang in new[]{"ko-KR","en-US"})Check(lang+": compact size rows/reset, crop caption, all three picker buttons and responsive footer",()=>{
   L.Load(lang);var settings=new Settings(Path.Combine(root,lang+".ini")){Language=lang,WebcamKeepAspect=false,WebcamSize=150,WebcamHeightSize=140,WebcamCropRegion=new(.2f,.2f,.4f,.4f),WebcamBlurRegion=new(.2f,.2f,.4f,.4f),WebcamMosaicRegion=new(.2f,.2f,.4f,.4f)};
   using var f=new EncoderSettingsForm(settings);typeof(EncoderSettingsForm).GetField("webcamLoaded",F)!.SetValue(f,true);f.Show();f.Tabs.SelectedIndex=2;Application.DoEvents();var canvas=Field<WebcamCanvas>(f,"webcamCanvas");canvas.SetFrame(new byte[480*270*4],480,270);
   var sizeRows=f.WebcamScale.Parent!;if(f.WebcamScale.Maximum!=150||f.WebcamHeightScale.Maximum!=150||f.WebcamScale.Width>=290||sizeRows.Controls.OfType<Label>().First().Width>=180)throw new Exception("Size layout");var reset=All(f).OfType<Button>().Single(b=>b.Name=="webcamResetSize");if(!reset.Text.Contains('\n')||reset.Right>sizeRows.Width)throw new Exception("Reset button");reset.PerformClick();if(f.WebcamScale.Value!=30||f.WebcamHeightScale.Value!=30||f.WebcamKeepAspect.Checked)throw new Exception("Reset values");var crop=All(f).OfType<Button>().Single(b=>b.Name=="webcamCropArea");if(!crop.Parent!.Controls.OfType<Label>().Single().Text.Contains('\n')||crop.Left>=200)throw new Exception("Crop caption/alignment");
   foreach(string name in new[]{"webcamCropArea","blurEffectArea","mosaicEffectArea"}){
    var button=All(f).OfType<Button>().Single(b=>b.Name==name);f.Pages[4].ScrollControlIntoView(button.Parent!);bool opened=false;using var timer=new System.Windows.Forms.Timer{Interval=20};timer.Tick+=(s,e)=>{var dialog=Application.OpenForms.OfType<WebcamEffectRegionForm>().FirstOrDefault();if(dialog is null)return;timer.Stop();opened=true;var all=All(dialog).OfType<Button>().Single(b=>b.Name=="selectAll");all.PerformClick();if(dialog.RegionSelection!=new RectangleF(0,0,1,1))throw new Exception("Select all");dialog.Width=440;Application.DoEvents();var hint=All(dialog).OfType<Label>().Single(b=>b.Name=="selectAllHint");var buttons=All(dialog).OfType<Button>().ToArray();if(hint.Visible||buttons.Any(b=>!b.Visible||b.Left<0||b.Right>b.Parent!.ClientSize.Width)||buttons.OrderBy(b=>b.Left).Zip(buttons.OrderBy(b=>b.Left).Skip(1),(a,b)=>a.Right>=b.Left).Any(x=>x))throw new Exception("Small dialog controls");dialog.Width=1000;Application.DoEvents();if(!hint.Visible)throw new Exception("Hint not restored");using(var bmp=new Bitmap(dialog.Width,dialog.Height)){dialog.DrawToBitmap(bmp,new(Point.Empty,dialog.Size));bmp.Save(Path.Combine(root,lang+"-"+name+".png"));}dialog.DialogResult=DialogResult.OK;dialog.Close();};timer.Start();button.PerformClick();timer.Stop();if(!opened)throw new Exception("Picker not opened "+name);
   }
   var saved=f.ReadWebcamOptions();if(saved.CropRegion is not null||saved.BlurRegion!=new RectangleF(0,0,1,1)||saved.MosaicRegion!=new RectangleF(0,0,1,1))throw new Exception("Picker results not applied");f.Pages[4].AutoScrollPosition=Point.Empty;using(var bmp=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bmp,new(Point.Empty,f.Size));bmp.Save(Path.Combine(root,lang+"-settings.png"));}f.Close();
  });
  Check("Outside double click selects full image, inside double click retains region, cancel unchanged",()=>{
   using var bitmap=new Bitmap(640,480);var initial=new RectangleF(.25f,.25f,.5f,.5f);using var form=new WebcamEffectRegionForm(bitmap,initial);form.Show();Application.DoEvents();var c=Field<PictureBox>(form,"preview");var bounds=Prop<Rectangle>(form,"ImageBounds");var p=new Point(bounds.Left+20,bounds.Top+20);Mouse(c,"OnMouseDown",p);Mouse(c,"OnMouseUp",p);Mouse(c,"OnMouseDown",p,2);Mouse(c,"OnMouseUp",p,2);if(form.RegionSelection!=new RectangleF(0,0,1,1))throw new Exception("Outside double click");typeof(WebcamEffectRegionForm).GetField("selected",F)!.SetValue(form,initial);p=new(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2);Mouse(c,"OnMouseDown",p,2);Mouse(c,"OnMouseUp",p,2);if(form.RegionSelection!=initial)throw new Exception("Inside double click changed region");Mouse(c,"OnMouseDown",p);Mouse(c,"OnMouseMove",new(p.X+20,p.Y+20));Mouse(c,"OnMouseMove",p);Mouse(c,"OnMouseUp",p);if(form.RegionSelection!=initial)throw new Exception("Drag return did not restore original");form.Close();
  });
 }
}
