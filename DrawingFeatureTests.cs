using System.Drawing.Drawing2D;
using System.Reflection;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class DrawingFeatureTests
{
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,F)!.GetValue(o)!;
    static object? Call(object o,string name,params object[] args)=>o.GetType().GetMethod(name,F)!.Invoke(o,args);
    static void Pump(int ms=40){long end=Environment.TickCount64+ms;do{Application.DoEvents();Thread.Sleep(2);}while(Environment.TickCount64<end);}
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"drawing-feature-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name)=>new(Path.Combine(root,name+".ini")){Language=name.StartsWith("en-US")?"en-US":"ko-KR",StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",DrawingToggleKey="",WebcamPreviewKey="",MousePreviewKey="",Webcam=false,SystemAudio=false,Microphone=false,Mode="화면만"};
        Bitmap Render(DrawingItem item){var bitmap=new Bitmap(320,240);using var g=Graphics.FromImage(bitmap);g.Clear(Color.Transparent);DrawingGraphics.Paint(g,item,bitmap.Size);return bitmap;}
        Check("Four dashed shapes render gaps; pencil ignores dashed flag",()=>
        {
            foreach(var tool in new[]{DrawingTool.Line,DrawingTool.Arrow,DrawingTool.Rectangle,DrawingTool.Ellipse})
            {
                var item=new DrawingItem(tool,[new(.1f,.2f),new(.8f,.75f)],new(Color.Red.ToArgb(),4));using var solid=Render(item);using var dashed=Render(item with{Style=item.Style with{Dashed=true}});int a=0,b=0;for(int y=0;y<240;y++)for(int x=0;x<320;x++){if(solid.GetPixel(x,y).A>100)a++;if(dashed.GetPixel(x,y).A>100)b++;}if(b>=a*.9||b<=a*.2)throw new Exception(tool+" dash pixel count "+a+" / "+b);
                using var window=new DrawingInkWindow();window.Present(item with{Style=item.Style with{Dashed=true}},new(20,30,320,240));if(!window.Visible)throw new Exception("Native dash missing");
            }
            if(DrawingEffects.SupportsDash(DrawingTool.Pencil)||DrawingEffects.SupportsDash(DrawingTool.Brush))throw new Exception("Unexpected dash tool");
        });
        Check("Partial eraser cuts only existing drawings, supports one-step undo and preserves future strokes",()=>
        {
            var doc=new DrawingDocument();doc.SetEnabled(true);var line=new DrawingItem(DrawingTool.Line,[new(.1f,.5f),new(.9f,.5f)],new(Color.Red.ToArgb(),8));doc.Commit(line);doc.PreviewErase([new(.5f,.3f),new(.5f,.7f)],30,new(320,240));using(var erased=Render(doc.Snapshot.Items.Single())){if(erased.GetPixel(160,120).A!=0||erased.GetPixel(60,120).R<240)throw new Exception("Partial erase pixels");}doc.Preview(null);if(doc.Snapshot.Items.Single().Cuts is not null)throw new Exception("Cancelled preview changed document");doc.CommitErase([new(.5f,.3f),new(.5f,.7f)],30,new(320,240));if(DrawingGraphics.Hit(doc.Snapshot,new(320,240),new(160,120))!=-1)throw new Exception("Erased hole hit");doc.Commit(line with{Style=line.Style with{Color=Color.Blue.ToArgb()}});using(var image=Render(doc.Snapshot.Items[1]))if(image.GetPixel(160,120).B<240)throw new Exception("Future drawing erased");doc.Undo();doc.Undo();if(doc.Snapshot.Items.Single().Cuts is not null)throw new Exception("Erase undo");
        });
        Check("Partial eraser clips to the visible part of a fixed recording canvas",()=>
        {
            using var main=new MainForm(Config("erase-clipped"),preview:true);
            var controller=Field<DrawingController>(main,"drawingController");var document=controller.Document;
            document.SetEnabled(true);
            document.Commit(new(DrawingTool.Line,[new(.1f,.5f),new(.9f,.5f)],new(Color.Red.ToArgb(),8)));
            controller.Input.Bounds=new(40,50,200,160);controller.Input.FixedCanvasSize=new Size(320,240);
            controller.Select(DrawingTool.Eraser);
            void Mouse(string name,int x)=>Call(controller.Input,name,new MouseEventArgs(MouseButtons.Left,1,x,120,0));
            Mouse("OnMouseDown",198);Mouse("OnMouseUp",250);
            using(var erased=Render(document.Snapshot.Items.Single()))
                if(erased.GetPixel(198,120).A!=0||erased.GetPixel(200,120).R<240||erased.GetPixel(246,120).R<240)
                    throw new Exception("Partial eraser crossed the visible boundary");
            document.Undo();
            if(document.Snapshot.Items.Single().Cuts is not null)throw new Exception("Clipped erase undo");
        });
        Check("Erased areas move with their item and preserve normalized locations when resizing",()=>
        {
            var doc=new DrawingDocument();var line=new DrawingItem(DrawingTool.Line,[new(.1f,.5f),new(.9f,.5f)],new(Color.Red.ToArgb(),8));doc.Commit(line);doc.CommitErase([new(.5f,.5f)],30,new(320,240));var moved=doc.Snapshot.Items.Single().Move(.1f,.1f);using var mask=DrawingGraphics.Shape(moved,new(640,480));if(mask.IsVisible(384,288)||!mask.IsVisible(200,288))throw new Exception("Moved cut lost");
        });
        Check("Native layer bitmap applies cuts to text and number components",()=>
        {
            foreach(var item in new[]{new DrawingItem(DrawingTool.Text,[new(.15f,.2f)],new(Color.Black.ToArgb(),FontSize:70,TextBackground:Color.Yellow.ToArgb(),BackgroundTransparency:0,OutlineWidth:2,ShadowOffset:5),"WWW"),new DrawingItem(DrawingTool.Number,[new(.5f,.5f)],new(Color.Black.ToArgb()),Number:1,NumberSize:120)})
            {
                var cut=new DrawingCut([new(.5f,.5f)],50);var value=item with{Cuts=[cut]};using var window=new DrawingInkWindow();window.Present(value,new(20,30,320,240));foreach(var surface in new[]{window.Surface,Field<PassiveOverlaySurface>(window,"background"),Field<PassiveOverlaySurface>(window,"border"),Field<PassiveOverlaySurface>(window,"outlineLayer")})if(surface.Visible){var at=new Point(180-surface.Bounds.X,150-surface.Bounds.Y);if(at.X>=0&&at.Y>=0&&at.X<surface.Image!.Width&&at.Y<surface.Image.Height&&surface.Image.GetPixel(at.X,at.Y)!=Color.FromArgb(1,2,3))throw new Exception("Native erased pixel still painted");}
            }
        });
        Check("Text background defaults transparent; outline and shadow extend rendered glyphs without box border",()=>
        {
            var item=new DrawingItem(DrawingTool.Text,[new(.1f,.2f)],new(Color.Black.ToArgb(),FontSize:40),"Text");if(item.Style.BackgroundTransparency!=100||item.Style.OutlineWidth!=0||item.Style.ShadowOffset!=0)throw new Exception("Defaults");using var plain=Render(item);using var decorated=Render(item with{Style=item.Style with{TextBackground=Color.Yellow.ToArgb(),BackgroundTransparency=0,OutlineColor=Color.Blue.ToArgb(),OutlineWidth=2,ShadowColor=Color.Red.ToArgb(),ShadowOffset=12,ShadowTransparency=0}});int yellow=0,blue=0,red=0;for(int y=0;y<240;y++)for(int x=0;x<320;x++){var c=decorated.GetPixel(x,y);if(c.R>220&&c.G>220&&c.B<40)yellow++;if(c.B>220&&c.R<40)blue++;if(c.R>220&&c.G<40)red++;}if(yellow<100||blue<50||red<20)throw new Exception($"Missing text effects {yellow}/{blue}/{red}");decorated.Save(Path.Combine(root,"text-effects.png"));
        });
        Check("Inline local Ctrl+B/I/U/T toggle format and committed object keeps final style",()=>
        {
            using var main=new MainForm(Config("typing"),preview:true);var c=Field<DrawingController>(main,"drawingController");c.Select(DrawingTool.Text);c.EditText(new(100,100),new(60,60,500,400));var editor=c.TextEditor!;editor.Editor.Text="Formatted";foreach(var key in new[]{Keys.B,Keys.I,Keys.U,Keys.T}){object[] args=[Message.Create(editor.Handle,0x100,IntPtr.Zero,IntPtr.Zero),Keys.Control|key];if(!(bool)Call(editor,"ProcessCmdKey",args)!)throw new Exception("Local shortcut not handled");}editor.Finish();if(c.Document.Snapshot.Items.Single().Style.FontStyle!=(FontStyle.Bold|FontStyle.Italic|FontStyle.Underline|FontStyle.Strikeout))throw new Exception("Final style not committed");
        });
        foreach(var code in new[]{"ko-KR","en-US"})Check(code+": right-click variants, icon formatting and eraser-only size settings",()=>
        {
            L.Load(code);using var main=new MainForm(Config(code),preview:true);var c=Field<DrawingController>(main,"drawingController");c.Document.SetEnabled(true);var capture=new Rectangle(70,100,500,380);c.Update(capture,true);
            foreach(var tool in new[]{DrawingTool.Pointer,DrawingTool.Move}){Call(c.Toolbar.Buttons[tool],"OnMouseUp",new MouseEventArgs(MouseButtons.Right,1,10,10,0));if(c.Toolbar.ValuePopup is not null)throw new Exception("Pointer/Move opened settings");}
            foreach(var tool in new[]{DrawingTool.Line,DrawingTool.Arrow,DrawingTool.Rectangle,DrawingTool.Ellipse,DrawingTool.Eraser})
            {
                Call(c.Toolbar.Buttons[tool],"OnMouseUp",new MouseEventArgs(MouseButtons.Right,1,10,10,0));Pump();var popup=c.Toolbar.ValuePopup!;var rootPanel=popup.Items.OfType<ToolStripControlHost>().Single().Control;var variant=(Button)rootPanel.Controls.Find("toolVariant",true).Single();if(code=="ko-KR"&&tool is DrawingTool.Rectangle or DrawingTool.Eraser){using var shot=new Bitmap(rootPanel.Width,rootPanel.Height);rootPanel.DrawToBitmap(shot,rootPanel.ClientRectangle);shot.Save(Path.Combine(root,code+"-"+tool+"-variants.png"));}variant.PerformClick();Pump();if(tool==DrawingTool.Eraser){if(c.Tool!=DrawingTool.StrokeEraser)throw new Exception("Stroke eraser not selected");}else if(!c.Style.Dashed)throw new Exception("Dash not selected");Pump();c.Toolbar.Buttons[tool].PerformClick();if(tool==DrawingTool.Eraser&&c.Tool!=DrawingTool.StrokeEraser||tool!=DrawingTool.Eraser&&!c.Style.Dashed)throw new Exception("Primary tool did not retain variant");Call(c.Toolbar.Buttons[tool],"OnMouseUp",new MouseEventArgs(MouseButtons.Right,1,10,10,0));Pump();var opposite=c.Toolbar.ValuePopup!.Items.OfType<ToolStripControlHost>().Single().Control.Controls.Find("toolVariant",true).OfType<Button>().Single();opposite.PerformClick();Pump();
            }
            Call(c.Toolbar.Buttons[DrawingTool.Eraser],"OnMouseUp",new MouseEventArgs(MouseButtons.Right,1,10,10,0));Pump();var menu=c.Toolbar.ValuePopup!;var panel=menu.Items.OfType<ToolStripControlHost>().Single().Control;if(panel.Controls.Find("eraserSize",true).Length!=1||panel.Controls.Find("lineWidth",true).Length!=0||panel.Controls.Find("transparency",true).Length!=0)throw new Exception("Wrong eraser settings");menu.Close();Pump();
            Call(c.Toolbar.Buttons[DrawingTool.Text],"OnMouseUp",new MouseEventArgs(MouseButtons.Right,1,10,10,0));Pump(250);menu=c.Toolbar.ValuePopup!;panel=menu.Items.OfType<ToolStripControlHost>().Single().Control;foreach(var (flag,letter) in new[]{(FontStyle.Bold,"B"),(FontStyle.Italic,"I"),(FontStyle.Underline,"U"),(FontStyle.Strikeout,"S")}){var box=(CheckBox)panel.Controls.Find("font"+flag,true).Single();if(box.Text!=letter||!box.Font.Style.HasFlag(flag))throw new Exception("Format glyph");}((DrawingSettingsPopup)menu).LocalCommand!(Keys.Control|Keys.B);if(!((CheckBox)panel.Controls.Find("fontBold",true).Single()).Checked)throw new Exception("Shortcut/icon not synchronized");var safe=DrawingSettingsPopup.SafeBounds(Screen.FromControl(c.Toolbar).WorkingArea);if(!safe.Contains(menu.Bounds))throw new Exception("Text settings overlap taskbar");using(var image=new Bitmap(panel.Width,panel.Height)){panel.DrawToBitmap(image,panel.ClientRectangle);image.Save(Path.Combine(root,code+"-text-settings.png"));}menu.Close();Pump();c.Update(capture,false);
        });
        Check("Partial eraser drag uses one undo operation; stroke eraser retains original delete behavior",()=>
        {
            using var main=new MainForm(Config("erase-input"),preview:true);var c=Field<DrawingController>(main,"drawingController");c.Document.SetEnabled(true);c.Document.Commit(new(DrawingTool.Line,[new(.1f,.5f),new(.9f,.5f)],new(Color.Red.ToArgb(),8)));c.Input.Bounds=new(40,50,320,240);c.Select(DrawingTool.Eraser);void Mouse(string name,int x,int y)=>Call(c.Input,name,new MouseEventArgs(MouseButtons.Left,1,x,y,0));Mouse("OnMouseDown",160,90);Mouse("OnMouseMove",160,150);Mouse("OnMouseUp",160,150);if(c.Document.Snapshot.Items.Single().Cuts?.Length!=1)throw new Exception("Erase not committed");c.Document.Undo();if(c.Document.Snapshot.Items.Single().Cuts is not null)throw new Exception("Erase needs multiple undo");c.Select(DrawingTool.StrokeEraser);Mouse("OnMouseDown",60,120);if(c.Document.Snapshot.Items.Length!=0)throw new Exception("Stroke delete");
        });
        foreach(string mode in new[]{"FFV1","MF"})Check(mode+": actual encoder saves dashed drawing, text effects and partial erase",()=>
        {
            var task=Task.Run(async()=>{var folder=Path.Combine(root,"record-"+mode);Directory.CreateDirectory(folder);var s=Config("record-"+mode);s.OutputFolder=folder;s.Area=new(0,0,320,240);s.Codec=mode=="FFV1"?"FFV1":"H264";s.Container=mode=="FFV1"?"mkv":"mp4";s.Fps=30;s.FixedFps=false;s.Hardware=false;s.Drawing.SetEnabled(true);s.Drawing.Commit(new(DrawingTool.Line,[new(.1f,.5f),new(.9f,.5f)],new(Color.Red.ToArgb(),8)));s.Drawing.Commit(new(DrawingTool.Text,[new(.1f,.1f)],new(Color.Black.ToArgb(),FontSize:24,TextBackground:Color.Yellow.ToArgb(),BackgroundTransparency:0,OutlineColor:Color.Blue.ToArgb(),OutlineWidth:2,ShadowOffset:8),"Test"));s.Drawing.Commit(new(DrawingTool.Rectangle,[new(.1f,.7f),new(.8f,.9f)],new(Color.Blue.ToArgb(),4,Dashed:true)));s.Drawing.CommitErase([new(.5f,.5f)],30,s.Area.Size);
                AudioCaptureSession Audio(Settings a,string p)=>new(a,p,Array.Empty<WaveFormat>());using IRecordingSession session=mode=="FFV1"?new DirectRecordingSession(s,()=>new ScreenFixture(),Audio):new RecordingSession(s,Audio,overlaySourceFactory:()=>new ScreenFixture());var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();await Task.Delay(400);session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(40));if(!result.Item1)throw new Exception(result.Item2);using var tools=ToolPaths.Use(s);string video=Directory.GetFiles(folder,"*."+s.Container).Single(),raw=Path.Combine(folder,"decoded.bgra");var decoded=await RecordingSession.RunFfmpeg(["-v","error","-i",video,"-frames:v","1","-pix_fmt","bgra","-f","rawvideo",raw],20);if(decoded.Code!=0)throw new Exception(decoded.Log);var bytes=File.ReadAllBytes(raw);int hole=(120*320+160)*4,line=(120*320+60)*4;if(bytes[hole+2]>30||bytes[line+2]<190)throw new Exception("Saved erase differs from drawing");});long end=Environment.TickCount64+90000;while(!task.IsCompleted&&Environment.TickCount64<end)Pump(10);if(!task.IsCompleted)throw new TimeoutException();task.GetAwaiter().GetResult();
        });
    }
    sealed class ScreenFixture:DirectRecordingSession.IFrameSource{bool first=true;public int Read(byte[] pixels){if(!first)return 0;first=false;Array.Fill(pixels,(byte)10);return 1;}public void MoveTo(Point p){}public void Dispose(){}}
}
