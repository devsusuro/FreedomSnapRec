using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class DrawingTests
{
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,F)!.GetValue(o)!;
    static object? Call(object o,string name,params object[] args)=>o.GetType().GetMethod(name,F)!.Invoke(o,args);
    [DllImport("user32.dll")]static extern bool GetWindowDisplayAffinity(IntPtr window,out uint affinity);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,int msg,IntPtr w,IntPtr l);
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"drawing-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        void Pump(Task task){var until=DateTime.UtcNow.AddSeconds(90);while(!task.IsCompleted&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}if(!task.IsCompleted)throw new TimeoutException();task.GetAwaiter().GetResult();}
        Settings Config(string name){var dir=Path.Combine(root,name);Directory.CreateDirectory(dir);return new(Path.Combine(dir,"test.ini")){Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location,new Size(320,240)),OutputFolder=dir,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",WebcamPreviewKey="",MousePreviewKey="",Mode="화면만",SystemAudio=false,Microphone=false,Webcam=false,Fps=30,FixedFps=false};}
        DrawingItem Item(DrawingTool tool)=>new(tool,[new(.1f,.15f),new(.7f,.6f)],new(Color.Red.ToArgb(),5),"Text",Number:12);
        Check("Immutable publication, live preview, undo, clear, replacement and ON/OFF retention",()=>
        {
            var doc=new DrawingDocument();doc.SetEnabled(true);var item=Item(DrawingTool.Line);doc.Commit(item);var old=doc.Snapshot;doc.Preview(item.Move(.1f,.1f),0);if(doc.Snapshot.Items[0]==old.Items[0])throw new Exception("Preview missing");doc.Preview(null);if(doc.Snapshot.Items[0]!=item)throw new Exception("Preview modified committed state");doc.SetEnabled(false);if(doc.Snapshot.Enabled||doc.Snapshot.Items.Length!=1)throw new Exception("Off removed items");doc.SetEnabled(true);doc.Clear();doc.Undo();if(doc.Snapshot.Items.Length!=1)throw new Exception("Undo clear");doc.Delete(0);doc.Undo();if(old.Items.Length!=1||doc.Snapshot.Items.Length!=1)throw new Exception("Snapshot/undo");
        });
        Check("All drawing kinds render, alpha is exact, RGB outside strokes stays intact",()=>
        {
            foreach(var tool in new[]{DrawingTool.Pencil,DrawingTool.Brush,DrawingTool.Line,DrawingTool.Arrow,DrawingTool.Rectangle,DrawingTool.Ellipse,DrawingTool.Number,DrawingTool.Text})
            {
                var doc=new DrawingDocument();doc.SetEnabled(true);doc.Commit(Item(tool));using var renderer=new DrawingFrameRenderer();var bytes=Enumerable.Repeat((byte)10,320*240*4).ToArray();renderer.Composite(bytes,new(320,240),doc.Snapshot);if(!bytes.Where((_,i)=>i%4!=3).Any(v=>v>40))throw new Exception("No rendered "+tool);int outside=(239*320+319)*4;if(bytes[outside]!=10||bytes[outside+1]!=10||bytes[outside+2]!=10||bytes[outside+3]!=10)throw new Exception("Outside pixels "+tool);
            }
            var brush=new DrawingDocument();brush.SetEnabled(true);brush.Commit(new(DrawingTool.Brush,[new(.2f,.5f),new(.8f,.5f)],new(Color.Yellow.ToArgb(),20,60)));using var blend=new DrawingFrameRenderer();var raw=Enumerable.Repeat((byte)10,320*240*4).ToArray();blend.Composite(raw,new(320,240),brush.Snapshot);int k=(120*320+160)*4;if(raw[k]!=6||raw[k+1]!=108||raw[k+2]!=108)throw new Exception($"Brush alpha {raw[k]}/{raw[k+1]}/{raw[k+2]}");
        });
        Check("Toolbar outside/inside/fullscreen/negative-monitor placement and height limits",()=>
        {
            var work=new Rectangle(0,0,1920,1080);var outside=DrawingController.ToolbarBounds(new(100,100,600,448),work,44,570);if(outside.Left<=700||!work.Contains(outside))throw new Exception("Outside");var inside=DrawingController.ToolbarBounds(work,work,44,570);if(inside.Right>1920||inside.Right<1900||!work.Contains(inside))throw new Exception("Fullscreen");var negative=new Rectangle(-1280,0,1280,720);if(!negative.Contains(DrawingController.ToolbarBounds(negative,negative,61,570)))throw new Exception("Negative monitor");if(DrawingController.ToolbarBounds(new(0,0,300,200),new(0,0,800,400),61,570).Height>400)throw new Exception("Short monitor");
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": toolbar ordering, immediate tooltips, brush defaults, input move/erase/number, capture exclusion and show/hide",()=>
        {
            var s=Config(code);s.Language=code;using var main=new MainForm(s,preview:true);main.ShowInTaskbar=false;main.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(main,"inputs");if(inputs["TextOverlay"].Width!=33||inputs["Drawing"].Width!=33||inputs["Drawing"].Left<inputs["TextOverlay"].Right)throw new Exception("Main buttons");
            ((CheckBox)inputs["Drawing"]).Checked=true;if(!s.Drawing.Snapshot.Enabled||!main.HasPendingSettings)throw new Exception("Main toggle/pending");var controller=Field<DrawingController>(main,"drawingController");var capture=new Rectangle(10,30,600,448);controller.Update(capture,true);Application.DoEvents();
            var keys=controller.Toolbar.Buttons.Keys.ToArray();if(Array.IndexOf(keys,DrawingTool.Brush)!=Array.IndexOf(keys,DrawingTool.Pencil)+1||Array.IndexOf(keys,DrawingTool.Number)!=Array.IndexOf(keys,DrawingTool.Ellipse)+1||Array.IndexOf(keys,DrawingTool.Text)!=Array.IndexOf(keys,DrawingTool.Number)+1)throw new Exception("Order");var tips=Field<ToolTip>(controller.Toolbar,"hint");if(tips.InitialDelay!=0||tips.ReshowDelay!=0||controller.Toolbar.Buttons.Values.Any(b=>string.IsNullOrEmpty(tips.GetToolTip(b))))throw new Exception("Tooltips");
            var panel=controller.Toolbar.Controls.OfType<FlowLayoutPanel>().Single();if(panel.VerticalScroll.Visible||panel.HorizontalScroll.Visible||controller.Toolbar.Buttons.Values.Any(b=>!panel.ClientRectangle.Contains(b.Bounds)))throw new Exception("Toolbar icons clipped");
            controller.Select(DrawingTool.Brush);if(controller.Style.Color!=Color.Yellow.ToArgb()||controller.Style.Transparency!=60)throw new Exception("Brush defaults");
            Call(controller.Toolbar,"ShowValue",DrawingTool.Width);Application.DoEvents();var popup=controller.Toolbar.ValuePopup??throw new Exception("Width popup missing");if(!popup.Visible||!GetWindowDisplayAffinity(popup.Handle,out var popupAffinity)||popupAffinity!=0x11)throw new Exception("Popup capture exclusion");var popupPanel=(FlowLayoutPanel)popup.Items.OfType<ToolStripControlHost>().Single().Control;((NumericUpDown)popupPanel.Controls.Find("lineWidth",true).Single()).Value=25;if(controller.Style.Width!=25||((TrackBar)popupPanel.Controls.Find("lineWidthSlider",true).Single()).Value!=25)throw new Exception("Popup value synchronization");popup.Close();
            void Mouse(string method,int x,int y,int clicks=1)=>Call(controller.Input,method,new MouseEventArgs(MouseButtons.Left,clicks,x,y,0));
            controller.Select(DrawingTool.Pencil);Mouse("OnMouseDown",40,50);Mouse("OnMouseMove",120,100);Mouse("OnMouseUp",160,130);if(s.Drawing.Snapshot.Items.Length!=1)throw new Exception("Pencil commit");var original=s.Drawing.Snapshot.Items[0];
            controller.Select(DrawingTool.Move);Mouse("OnMouseDown",100,85);Mouse("OnMouseMove",140,105);Mouse("OnMouseUp",140,105);if(s.Drawing.Snapshot.Items[0].Points[0].X<=original.Points[0].X)throw new Exception("Move");s.Drawing.Undo();controller.Select(DrawingTool.StrokeEraser);Mouse("OnMouseDown",100,85);if(s.Drawing.Snapshot.Items.Length!=0)throw new Exception("Erase");s.Drawing.Undo();
            controller.Select(DrawingTool.Number);Mouse("OnMouseDown",200,200);Mouse("OnMouseDown",250,200);if(s.Drawing.Snapshot.Items[^2].Number!=1||s.Drawing.Snapshot.Items[^1].Number!=2||controller.Numbers.Next!=3)throw new Exception("Number sequencing");controller.Numbers=controller.Numbers with{Next=1};Mouse("OnMouseDown",300,200);if(s.Drawing.Snapshot.Items[^1].Number!=1||s.Drawing.Snapshot.Items[^2].Number!=2)throw new Exception("Reset changed old numbers");
            controller.Update(capture,true);Application.DoEvents();if(!GetWindowDisplayAffinity(controller.Toolbar.Handle,out var affinity)||affinity!=0x11||!GetWindowDisplayAffinity(controller.Input.Handle,out affinity)||affinity!=0x11)throw new Exception("UI capture exclusion");var ink=Field<List<DrawingInkWindow>>(controller,"ink");if(ink.Any(w=>w.Visible&&(!GetWindowDisplayAffinity(w.Handle,out var a)||a!=0x11||SendMessage(w.Handle,0x84,IntPtr.Zero,IntPtr.Zero)!=(IntPtr)(-1))))throw new Exception("Ink exclusion/input");
            controller.Update(capture,false);controller.Update(capture,true);if(!ink.Take(s.Drawing.Snapshot.Items.Length).All(w=>w.Visible))throw new Exception("Redisplay lost strokes");
            controller.Update(capture,true,interactive:false);if(controller.Input.Visible||!controller.Toolbar.Visible||!ink.Take(s.Drawing.Snapshot.Items.Length).All(w=>w.Visible))throw new Exception("Modal editing hid drawings");controller.Update(capture,true);
            using(var image=new Bitmap(controller.Toolbar.Width,controller.Toolbar.Height)){controller.Toolbar.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(Path.Combine(root,code+"-toolbar.png"));}using(var image=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(Path.Combine(root,code+"-main.png"));}
            controller.Select(DrawingTool.Pointer);if(controller.Input.Visible||!controller.Toolbar.Visible)throw new Exception("Pointer mode");((CheckBox)inputs["Drawing"]).Checked=false;controller.Update(capture,false);if(controller.Toolbar.Visible||s.Drawing.Snapshot.Enabled||s.Drawing.Snapshot.Items.Length!=4)throw new Exception("Off retention");main.Close();
        });
        Check("Number/text dialogs expose independent values without mutating committed items",()=>
        {
            var numbers=new DrawingNumbers(12,48,Color.Yellow.ToArgb(),Color.Blue.ToArgb(),4);using var form=new DrawingNumberForm(numbers);if(form.Value!=numbers)throw new Exception("Number controls");Field<NumericUpDown>(form,"next").Value=1;if(form.Value.Next!=1||numbers.Next!=12)throw new Exception("Number reset");using var text=new DrawingTextForm("Hello\nWorld",new(Color.Red.ToArgb(),FontSize:30));if(text.Value!="Hello\nWorld"||text.Style.FontSize!=30)throw new Exception("Text input values");
        });
        Check("An item moved completely outside the canvas stays hidden after redisplay",()=>
        {
            using var window=new DrawingInkWindow();var capture=new Rectangle(10,10,320,240);window.Present(Item(DrawingTool.Line),capture);var outside=Item(DrawingTool.Line).Move(5,5);window.Present(outside,capture);window.Present(outside,capture);if(window.Visible)throw new Exception("Stale drawing redisplayed");
        });
        Check("No webcam: disabled button right-click opens settings with no device entries",()=>
        {
            using var main=new MainForm(Config("no-camera"),preview:true);main.ShowInTaskbar=false;main.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(main,"inputs");var button=inputs["Webcam"];if(button.Enabled)throw new Exception("Missing camera enabled toggle");var controls=Field<FlowLayoutPanel>(main,"controls");Call(controls,"OnMouseUp",new MouseEventArgs(MouseButtons.Right,1,button.Left+button.Width/2,button.Top+5,0));Application.DoEvents();var menu=button.ContextMenuStrip!;if(!menu.Visible||menu.Items.OfType<ToolStripMenuItem>().Count()!=1||menu.Items[1].Available)throw new Exception("Missing/no-camera menu entries");menu.Close();main.Close();
        });
        Check("Text preview checkerboard, outside cursor and eight resize handles update font controls",()=>
        {
            foreach(var edge in new[]{RectEdges.Left,RectEdges.Right,RectEdges.Top,RectEdges.Bottom,RectEdges.Left|RectEdges.Top,RectEdges.Right|RectEdges.Top,RectEdges.Left|RectEdges.Bottom,RectEdges.Right|RectEdges.Bottom})
            {
                using var canvas=new TextOverlayCanvas{Size=new Size(600,448),ReferenceSize=new Size(600,448),Options=new("Resize",X:.3f,Y:.3f)};_=canvas.Handle;
                Call(canvas,"OnMouseMove",new MouseEventArgs(MouseButtons.None,0,590,430,0));if(canvas.Cursor!=Cursors.Default)throw new Exception("Outside cursor");var box=(Rectangle)canvas.GetType().GetProperty("TextBounds",F)!.GetValue(canvas)!;
                int x=edge.HasFlag(RectEdges.Left)?box.Left:edge.HasFlag(RectEdges.Right)?box.Right:box.Left+box.Width/2,y=edge.HasFlag(RectEdges.Top)?box.Top:edge.HasFlag(RectEdges.Bottom)?box.Bottom:box.Top+box.Height/2;
                int dx=edge.HasFlag(RectEdges.Left)?-20:edge.HasFlag(RectEdges.Right)?20:0,dy=edge.HasFlag(RectEdges.Top)?-15:edge.HasFlag(RectEdges.Bottom)?15:0;
                Call(canvas,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,x,y,0));Call(canvas,"OnMouseMove",new MouseEventArgs(MouseButtons.Left,0,x+dx,y+dy,0));Call(canvas,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,x+dx,y+dy,0));if(canvas.Options.FontSize<=24)throw new Exception("Resize "+edge);
            }
            using var form=new EncoderSettingsForm(Config("resize"));form.Tabs.SelectedIndex=4;form.ShowInTaskbar=false;form.Show();Application.DoEvents();var sample=form.Tabs.SelectedTab!.Controls.OfType<TextOverlayCanvas>().Single();var bounds=(Rectangle)sample.GetType().GetProperty("TextBounds",F)!.GetValue(sample)!;Call(sample,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,bounds.Right,bounds.Bottom,0));Call(sample,"OnMouseMove",new MouseEventArgs(MouseButtons.Left,0,bounds.Right+35,bounds.Bottom+20,0));Call(sample,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,bounds.Right+35,bounds.Bottom+20,0));if(form.TextEditor.ReadOptions().FontSize!=sample.Options.FontSize||sample.Options.FontSize<=24)throw new Exception("Font control sync");
            using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(Path.Combine(root,"text-resize.png"));}form.Close();
        });
        foreach(string mode in new[]{"lossless","automatic"})Check(mode+": dynamic drawing frames encoded while static, pause/resume, disabled strokes disappear",()=>Pump(Task.Run(async()=>
        {
            var s=Config("record-"+mode);s.Codec=mode=="lossless"?"FFV1":"H264";s.Container=mode=="lossless"?"mkv":"mp4";s.EncodingMode=mode=="automatic"?"Automatic":"Direct";s.Hardware=false;
            AudioCaptureSession Audio(Settings a,string p)=>new(a,p,Array.Empty<WaveFormat>());
            using IRecordingSession session=mode=="automatic"?new RecordingSession(s,Audio,overlaySourceFactory:()=>new StaticScreen()):new DirectRecordingSession(s,()=>new StaticScreen(),Audio);
            var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();await Task.Delay(200);s.Drawing.Commit(Item(DrawingTool.Arrow));s.Drawing.Commit(Item(DrawingTool.Number));s.Drawing.SetEnabled(true);await Task.Delay(300);session.TogglePause();int count=session.Frames;await Task.Delay(150);if(session.Frames!=count)throw new Exception("Frames during pause");session.TogglePause();s.Drawing.Commit(Item(DrawingTool.Text));await Task.Delay(250);s.Drawing.SetEnabled(false);await Task.Delay(250);session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(40));if(!result.Item1)throw new Exception(result.Item2);
            using var tools=ToolPaths.Use(s);string file=Directory.GetFiles(s.OutputFolder,"*."+s.Container).Single(),raw=Path.Combine(s.OutputFolder,"decoded.bgra");var decode=await RecordingSession.RunFfmpeg(["-v","error","-i",file,"-fps_mode","passthrough","-pix_fmt","bgra","-f","rawvideo",raw],30);if(decode.Code!=0)throw new Exception(decode.Log);var bytes=File.ReadAllBytes(raw);int stride=320*240*4,frames=bytes.Length/stride;bool Drawn(int f)=>bytes.Skip(f*stride).Take(stride).Where((_,i)=>i%4!=3).Any(v=>v>90);if(frames<4||Drawn(0)||Drawn(frames-1)||!Enumerable.Range(0,frames).Any(Drawn))throw new Exception("Encoded drawing state");
        })));
    }
    sealed class StaticScreen:DirectRecordingSession.IFrameSource
    {bool first=true;public int Read(byte[] pixels){if(!first)return 0;first=false;Array.Fill(pixels,(byte)10);return 1;}public void MoveTo(Point p){}public void Dispose(){}}
}
