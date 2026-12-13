using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class DisplayFixTests
{
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    [StructLayout(LayoutKind.Sequential)]struct Rect{public int L,T,R,B;}
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")]static extern bool GetWindowDisplayAffinity(IntPtr window,out uint mode);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,uint msg,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,uint msg,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern int GetWindowRgn(IntPtr window,IntPtr region);
    [DllImport("gdi32.dll")]static extern IntPtr CreateRectRgn(int l,int t,int r,int b);
    [DllImport("gdi32.dll")]static extern int GetRgnBox(IntPtr region,out Rect box);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,F)!.GetValue(o)!;
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"display-fix-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        void Pump(Task task){var end=DateTime.UtcNow.AddSeconds(90);while(!task.IsCompleted&&DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(4);}if(!task.IsCompleted)throw new TimeoutException();task.GetAwaiter().GetResult();}
        Check("Animated overlays cannot participate in menu/button hit testing or active-form changes",()=>
        {
            using var host=new Form{ShowInTaskbar=false,TopMost=true,StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(80,80,420,280)};var button=new Button{Text="Target",Bounds=new(30,40,180,70)};host.Controls.Add(button);host.Show();host.Activate();Application.DoEvents();
            var foreground=GetForegroundWindow();var active=GetActiveWindow();int forms=Application.OpenForms.Count;var p=button.PointToScreen(new(80,30));using var effect=new MouseEffectWindow();long now=Stopwatch.GetTimestamp();
            var options=new MouseEffectOptions(Highlight:true,Left:new(true,100,5,255,0,0,100,1000,"Disc","Grow"));
            for(int i=0;i<30;i++)
            {
                effect.Update(options,new(p,IntPtr.Zero,true,[new(p,0,now)],now+Stopwatch.Frequency*i/40),true);Application.DoEvents();
                if(IsWindowEnabled(effect.Handle)||Control.FromHandle(effect.Handle) is not null||WindowFromPoint(p)!=button.Handle)throw new Exception("Display window intercepted the button");
                if(GetActiveWindow()!=active||GetForegroundWindow()!=foreground||Application.OpenForms.Count!=forms)throw new Exception("Display changed active form/foreground");
            }
            int clicked=0;using var menu=new ContextMenuStrip();var item=new ToolStripMenuItem("Click once");item.Click+=(_,_)=>clicked++;menu.Items.Add(item);
            for(int cycle=0;cycle<3;cycle++)
            {
                menu.Show(host,new Point(40,130));Application.DoEvents();var local=new Point(item.Bounds.Left+20,item.Bounds.Top+item.Height/2);var screen=menu.PointToScreen(local);now=Stopwatch.GetTimestamp();
                for(int i=0;i<8;i++){effect.Update(options,new(screen,IntPtr.Zero,true,[new(screen,0,now)],now+Stopwatch.Frequency*i/30),true);Application.DoEvents();if(!menu.Visible||WindowFromPoint(screen)!=menu.Handle)throw new Exception("Animation dismissed/covered menu");}
                var xy=(IntPtr)((local.Y<<16)|(local.X&65535));PostMessage(menu.Handle,0x201,(IntPtr)1,xy);PostMessage(menu.Handle,0x202,IntPtr.Zero,xy);Application.DoEvents();if(clicked!=cycle+1)throw new Exception("Menu did not accept one click");
            }
            host.Close();
        });
        Check("Growing/shrinking ring and disc keep native bounds padded at every edge (4–400px)",()=>
        {
            foreach(int size in new[]{4,9,25,60,100,400})foreach(string shape in new[]{"Ring","Disc"})foreach(string animation in new[]{"Grow","Shrink"})
            {
                using var effect=new MouseEffectWindow();long start=Stopwatch.GetTimestamp();var options=new MouseEffectOptions(Left:new(true,size,Math.Min(4,size),255,0,0,100,1000,shape,animation));
                foreach(int ms in new[]{0,100,250,500,750,950})
                {
                    effect.Update(options,new(new(500,400),IntPtr.Zero,true,[new(new(500,400),0,start)],start+Stopwatch.Frequency*ms/1000),true);var surface=effect.Surface;
                    if(surface.NativeBounds.Size!=new Size(size+6,size+6)||surface.ClientSize!=surface.Image!.Size)throw new Exception("Native client clipped bitmap");
                    var rgn=CreateRectRgn(0,0,0,0);try{if(GetWindowRgn(effect.Handle,rgn)==0)throw new Exception("Missing native region");GetRgnBox(rgn,out var b);float progress=ms/1000f,scale=animation=="Grow"?.15f+.85f*progress:1-.85f*progress;int diameter=Math.Max(2,(int)(size*scale));if(Math.Abs((b.R-b.L)-diameter)>1||Math.Abs((b.B-b.T)-diameter)>1||b.L<2||b.T<2||b.R>size+4||b.B>size+4)throw new Exception($"Ellipse clipped: {size}/{shape}/{animation}/{ms}: {b.L},{b.T},{b.R},{b.B}");}finally{DeleteObject(rgn);}
                }
            }
        });
        Check("Drawing preview publishes matching bitmap/region, suppresses black erase and retains tiled bounds",()=>
        {
            using var window=new DrawingInkWindow();var capture=new Rectangle(20,30,320,240);Rectangle? stable=null;
            for(int i=0;i<30;i++)
            {
                var item=new DrawingItem(DrawingTool.Brush,[new(.1f,.15f),new((90+i/2)/320f,80/240f)],new(Color.Yellow.ToArgb(),18,60));window.Present(item,capture);var surface=window.Surface;
                if(surface.NativeBounds!=surface.Bounds||surface.Image!.Size!=surface.Bounds.Size||IsWindowEnabled(window.Handle)||Control.FromHandle(window.Handle) is not null)throw new Exception("Unmatched/native input-enabled drawing frame");
                if(SendMessage(window.Handle,0x14,IntPtr.Zero,IntPtr.Zero)!=(IntPtr)1)throw new Exception("Default black erase allowed");if(!GetWindowDisplayAffinity(window.Handle,out var mode)||mode!=0x11)throw new Exception("Exclusion lost");
                stable??=surface.Bounds;if(stable!=surface.Bounds)throw new Exception("A small stroke resized its HWND each mouse pixel");
                var middle=new Point((32+90+i/2)/2+capture.X-surface.Bounds.X,(36+80)/2+capture.Y-surface.Bounds.Y);var color=surface.Image.GetPixel(middle.X,middle.Y);if(color.R<240||color.G<240||!surface.Shape!.IsVisible(middle))throw new Exception("Blank/black stroke frame");
            }
        });
        Check("Number background is independently transparent in display region and recording raster",()=>
        {
            var options=new DrawingNumbers();if(!options.Transparent)throw new Exception("Default fill is opaque");using var form=new DrawingNumberForm(options);var check=Field<CheckBox>(form,"transparent");var fill=Field<RgbEditor>(form,"fill");if(!check.Checked||fill.Enabled)throw new Exception("Default controls");check.Checked=false;if(!fill.Enabled||form.Value.Transparent)throw new Exception("Fill toggle");check.Checked=true;if(!form.Value.Transparent)throw new Exception("Transparency toggle");
            var doc=new DrawingDocument();doc.SetEnabled(true);var number=new DrawingItem(DrawingTool.Number,[new(.5f,.5f)],new(Color.White.ToArgb()),Number:1,NumberSize:60,NumberFill:-1,NumberText:Color.Red.ToArgb(),NumberBackgroundTransparency:0);doc.Commit(number);using var renderer=new DrawingFrameRenderer();var pixels=Enumerable.Repeat((byte)10,160*160*4).ToArray();renderer.Composite(pixels,new(160,160),doc.Snapshot);int sample=(90*160+65)*4;if(pixels[sample]!=10||pixels[sample+1]!=10||pixels[sample+2]!=10)throw new Exception("Transparent interior changed RGB");using(var shape=DrawingGraphics.Shape(number,new(160,160)))if(shape.IsVisible(65,90))throw new Exception("Display fills transparent interior");
            doc.Commit(number with{NumberTransparent=false},0);pixels=Enumerable.Repeat((byte)10,pixels.Length).ToArray();renderer.Composite(pixels,new(160,160),doc.Snapshot);if(pixels[sample]<250||pixels[sample+1]<250||pixels[sample+2]<250)throw new Exception("Solid fill missing");
            using(var image=new Bitmap(160,160)){using var g=Graphics.FromImage(image);g.Clear(Color.DimGray);DrawingGraphics.Paint(g,number,new(160,160));image.Save(Path.Combine(root,"transparent-number.png"));}
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": monitor wording and audio-format parentheses only retained for shortcuts",()=>
        {
            L.Load(code);var s=new Settings(Path.Combine(root,code+".ini")){Language=code};using var main=new MainForm(s,preview:true);main.ShowInTaskbar=false;main.Show();Application.DoEvents();typeof(MainForm).GetMethod("BuildTargetMenu",F)!.Invoke(main,null);var menu=Field<ContextMenuStrip>(main,"targetMenu");var captions=menu.Items.OfType<ToolStripMenuItem>().Select(i=>i.Text??"").ToArray();string display=L.T("target.display");if(!captions.Any(t=>t.StartsWith(display))||!L.T("targetKeys.display").StartsWith(display))throw new Exception("Monitor label");string audio=captions.Single(t=>t.StartsWith(L.T("target.audioMp3")));if(audio.Count(c=>c=='(')!=1||!audio.EndsWith("(F5)")||L.T("target.audioAac").Contains('('))throw new Exception("Audio caption parentheses");main.Close();
        });
        Check("Encoded FFV1 preserves number transparency and changes it only when the item fill changes",()=>Pump(Task.Run(async()=>
        {
            string folder=Path.Combine(root,"record-number");Directory.CreateDirectory(folder);var s=new Settings(Path.Combine(folder,"test.ini")){OutputFolder=folder,Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location,new Size(160,160)),Codec="FFV1",Container="mkv",Mode="화면만",SystemAudio=false,Microphone=false,Fps=30,FixedFps=false};s.Drawing.SetEnabled(true);var item=new DrawingItem(DrawingTool.Number,[new(.5f,.5f)],new(Color.White.ToArgb()),Number:1,NumberSize:60,NumberFill:-1,NumberText:Color.Red.ToArgb(),NumberBackgroundTransparency:0);s.Drawing.Commit(item);
            using var session=new DirectRecordingSession(s,()=>new StaticScreen(),(a,p)=>new AudioCaptureSession(a,p,Array.Empty<WaveFormat>()));var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();await Task.Delay(250);s.Drawing.Commit(item with{NumberTransparent=false},0);await Task.Delay(250);s.Drawing.Commit(item,0);await Task.Delay(250);session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(30));if(!result.Item1)throw new Exception(result.Item2);using var tools=ToolPaths.Use(s);string file=Directory.GetFiles(folder,"*.mkv").Single(),raw=Path.Combine(folder,"decoded.bgra");var decoded=await RecordingSession.RunFfmpeg(["-v","error","-i",file,"-fps_mode","passthrough","-pix_fmt","bgra","-f","rawvideo",raw],20);if(decoded.Code!=0)throw new Exception(decoded.Log);var bytes=File.ReadAllBytes(raw);int stride=160*160*4,n=bytes.Length/stride,sample=(90*160+65)*4;byte Value(int frame)=>bytes[frame*stride+sample];if(n<3||Value(0)!=10||Value(n-1)!=10||!Enumerable.Range(0,n).Any(i=>Value(i)==255))throw new Exception("Encoded fill phases");
        })));
    }
    sealed class StaticScreen:DirectRecordingSession.IFrameSource
    {bool first=true;public int Read(byte[] pixels){if(!first)return 0;first=false;Array.Fill(pixels,(byte)10);return 1;}public void MoveTo(Point p){}public void Dispose(){}}
}


