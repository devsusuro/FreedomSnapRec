using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace FreedomSnapRec;
internal static class AreaPaintTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static object? Call(object target,string method,params object?[] args)=>target.GetType().GetMethod(method,Flags)!.Invoke(target,args);
    static void Set(object target,string field,object value)=>target.GetType().GetField(field,Flags)!.SetValue(target,value);
    sealed class PaintProbe : NativeWindow,IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] internal struct Rect{public int Left,Top,Right,Bottom;}
        [DllImport("user32.dll")] static extern bool GetUpdateRect(IntPtr window,out Rect rect,bool erase);
        internal readonly List<Rect> Regions=new();
        internal int Paints;
        internal PaintProbe(IntPtr handle)=>AssignHandle(handle);
        protected override void WndProc(ref Message message)
        {
            if(message.Msg==0xF){Paints++;if(GetUpdateRect(Handle,out var rect,false))Regions.Add(rect);}
            base.WndProc(ref message);
        }
        public void Dispose()=>ReleaseHandle();
    }
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,uint message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll",SetLastError=true)] static extern bool GetWindowDisplayAffinity(IntPtr window,out uint affinity);
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}finally{L.Load("ko-KR");}}
        Check("Buffered transparent overlay / colors / inner capture bounds and capture exclusion",()=>
        {
            using var area=new AreaForm(new Rectangle(80,120,320,180));area.Show();Application.DoEvents();
            bool Style(ControlStyles style)=>(bool)typeof(Control).GetMethod("GetStyle",Flags)!.Invoke(area,new object[]{style})!;
            foreach(var style in new[]{ControlStyles.UserPaint,ControlStyles.AllPaintingInWmPaint,ControlStyles.OptimizedDoubleBuffer,ControlStyles.ResizeRedraw})if(!Style(style))throw new Exception("Missing buffering style "+style);
            if(area.TransparencyKey!=Color.Magenta||area.CaptureArea!=new Rectangle(80,120,320,180))throw new Exception("Transparency or capture rectangle changed");
            void Pixels(string label,Color expected)
            {
                area.RefreshVisual(true);using var image=new Bitmap(area.Width,area.Height);area.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
                if(image.GetPixel(1,44).ToArgb()!=expected.ToArgb()||image.GetPixel(100,100).ToArgb()!=Color.Magenta.ToArgb()||image.GetPixel(1,1).ToArgb()!=Color.FromArgb(35,45,58).ToArgb())throw new Exception("Overlay pixels: "+label);
                image.Save(Path.Combine(directory,label+".png"));
            }
            Pixels("idle",Color.DeepSkyBlue);area.Locked=true;Pixels("recording",Color.Red);area.Paused=true;Pixels("paused",Color.DarkOrange);area.Saving=true;Pixels("saving",Color.FromArgb(255,128,64));area.Saving=false;area.FlashScreenshot();Pixels("screenshot",Color.Yellow);area.EndScreenshotFlash();Pixels("flash-ended",Color.DarkOrange);
            if(!GetWindowDisplayAffinity(area.Handle,out uint affinity)||affinity!=0x11)throw new Exception("Capture exclusion not retained");area.Close();
        });
        Check("Screenshot-only area overlay preserves desktop pixels and video exclusion",()=>
        {
            var config=Path.Combine(directory,$"area-window-screenshot-{Guid.NewGuid():N}.ini");
            var settings=new Settings(config);
            using(var dialog=new EncoderSettingsForm(settings))
            {
                if(dialog.IncludeAreaWindowInScreenshots.Checked)throw new Exception("Inclusion must default to off");
                dialog.IncludeAreaWindowInScreenshots.Checked=true;
                dialog.SaveValues();
            }
            if(!new Settings(config).IncludeAreaWindowInScreenshots)throw new Exception("Inclusion was not saved");

            using var area=new AreaForm(new Rectangle(80,120,320,180));
            area.Show();Application.DoEvents();
            area.Locked=true;
            for(int position=0;position<2;position++)
            {
                var capture=Rectangle.Inflate(area.CaptureArea,6,36);
                var pixels=Enumerable.Repeat((byte)0x7b,capture.Width*capture.Height*4).ToArray();
                area.IncludeInScreenshot(capture,pixels);
                int Pixel(Point p)=>BitConverter.ToInt32(pixels,((p.Y-capture.Y)*capture.Width+p.X-capture.X)*4);
                if(Pixel(new Point(area.Left+1,area.CaptureArea.Top+5))!=area.BorderColor.ToArgb()||
                    Pixel(area.PointToScreen(new Point(1,area.CaptionTop+1)))!=Color.FromArgb(35,45,58).ToArgb()||
                    Pixel(area.CaptureArea.Location+new Size(10,10))!=0x7b7b7b7b||
                    Pixel(capture.Location)!=0x7b7b7b7b)
                    throw new Exception("The screenshot overlay changed the wrong pixels");
                if(!GetWindowDisplayAffinity(area.Handle,out uint affinity)||affinity!=0x11)
                    throw new Exception("Screenshot inclusion may leak into video capture");
                area.ToggleCaptionPosition();
            }
            var clipped=new Rectangle(area.Left+2,area.CaptureArea.Top+6,8,8);
            var clippedPixels=new byte[clipped.Width*clipped.Height*4];
            area.IncludeInScreenshot(clipped,clippedPixels);
            if(BitConverter.ToInt32(clippedPixels)!=area.BorderColor.ToArgb()||
                BitConverter.ToInt32(clippedPixels,4*4)!=0)
                throw new Exception("Clipped overlay did not preserve the transparent interior");
            area.Hide();
            var hidden=new byte[area.Width*area.Height*4];
            area.IncludeInScreenshot(area.Bounds,hidden);
            if(hidden.Any(b=>b!=0))throw new Exception("Hidden area should stay hidden");
        });
        Check("Drawing toolbar follows screenshot inclusion without changing video exclusion",()=>
        {
            var settings=new Settings(Path.Combine(directory,$"toolbar-screenshot-{Guid.NewGuid():N}.ini"));
            using var form=new MainForm(settings,preview:true);
            form.Show();
            var drawing=(DrawingController)typeof(MainForm).GetField("drawingController",Flags)!.GetValue(form)!;
            var toolbar=drawing.Toolbar;
            toolbar.Location=new Point(420,120);
            toolbar.Show();Application.DoEvents();
            var capture=Rectangle.Inflate(toolbar.RectangleToScreen(toolbar.ClientRectangle),3,3);
            var pixels=new byte[capture.Width*capture.Height*4];
            Call(form,"IncludeScreenshotOverlays",capture,pixels);
            if(pixels.Any(x=>x!=0))throw new Exception("Unchecked option included the toolbar");
            settings.IncludeAreaWindowInScreenshots=true;
            Call(form,"IncludeScreenshotOverlays",capture,pixels);
            int Pixel(int x,int y)=>BitConverter.ToInt32(pixels,(y*capture.Width+x)*4);
            using var expected=new Bitmap(toolbar.Width,toolbar.Height);
            toolbar.DrawToBitmap(expected,new Rectangle(Point.Empty,expected.Size));
            var button=toolbar.Buttons[DrawingTool.Pencil];
            var icon=toolbar.PointToClient(button.PointToScreen(new Point(button.Width/2,button.Height/2)));
            if(Pixel(3,3)!=expected.GetPixel(0,0).ToArgb()||
                Pixel(3+icon.X,3+icon.Y)!=expected.GetPixel(icon.X,icon.Y).ToArgb()||
                Pixel(0,0)!=0||Pixel(capture.Width-1,capture.Height-1)!=0)
                throw new Exception("Toolbar screenshot pixels or clipping are incorrect");
            if(!GetWindowDisplayAffinity(toolbar.Handle,out uint affinity)||affinity!=0x11)
                throw new Exception("The drawing toolbar must remain excluded from video");
            toolbar.Hide();
            Array.Clear(pixels);
            Call(form,"IncludeScreenshotOverlays",capture,pixels);
            if(pixels.Any(x=>x!=0))throw new Exception("Hidden toolbar was included");
        });
        Check("Screenshot drawing keeps screen coordinates, transparency and erased pixels",()=>
        {
            var settings=new Settings(Path.Combine(directory,$"ink-screenshot-{Guid.NewGuid():N}.ini"));
            using var form=new MainForm(settings,preview:true);
            form.Show();
            var drawing=(DrawingController)typeof(MainForm).GetField("drawingController",Flags)!.GetValue(form)!;
            var canvas=new Rectangle(140,180,200,120);
            var clip=new Rectangle(canvas.X+60,canvas.Y+45,80,30);
            drawing.Document.SetEnabled(true);
            var stroke=new DrawingItem(DrawingTool.Line,[new(.1f,.5f),new(.9f,.5f)],new(Color.Red.ToArgb(),8,50));
            drawing.Document.Commit(stroke);
            drawing.Document.CommitErase([new(.5f,.35f),new(.5f,.65f)],12,canvas.Size);
            drawing.Update(canvas,true,interactive:false);
            var layers=(List<DrawingInkWindow>)typeof(DrawingController).GetField("ink",Flags)!.GetValue(drawing)!;
            if(layers.Count!=1||!GetWindowDisplayAffinity(layers[0].Handle,out uint affinity)||affinity!=0x11)
                throw new Exception("Visible ink must retain video capture exclusion");
            byte[] Capture()
            {
                var pixels=Enumerable.Repeat((byte)32,clip.Width*clip.Height*4).ToArray();
                Call(form,"IncludeScreenshotOverlays",clip,pixels);
                return pixels;
            }
            if(Capture().Any(value=>value!=32))throw new Exception("Unchecked option captured drawing");
            settings.IncludeAreaWindowInScreenshots=true;
            var frame=Capture();
            int Sample(int x,int y,int channel)=>(y*clip.Width+x)*4+channel;
            if(frame[Sample(10,15,2)]!=144||frame[Sample(10,15,0)]!=16||
                frame[Sample(40,15,2)]!=32||frame[Sample(70,15,2)]!=144||frame[Sample(10,0,2)]!=32)
                throw new Exception("Wrong clipping, transparency or erased pixels");
            drawing.Update(canvas,false);
            if(Capture().Any(value=>value!=32))throw new Exception("Hidden drawing was captured");
        });
        Check("Resolution menus leave a one-pixel gap and switch in both directions on the next click",()=>
        {
            var settings=new Settings(Path.Combine(directory,$"menu-switch-{Guid.NewGuid():N}.ini"));
            using var form=new MainForm(settings,preview:true);
            form.Show();
            var area=(AreaForm)typeof(MainForm).GetField("area",Flags)!.GetValue(form)!;
            var right=(ContextMenuStrip)typeof(MainForm).GetField("presetMenu",Flags)!.GetValue(form)!;
            var left=form.resolutionMenu;
            var work=Screen.PrimaryScreen!.WorkingArea;
            area.SetArea(new Rectangle(work.Left+24,work.Top+160,400,300));
            area.Show();
            void Pump(){long end=Environment.TickCount64+80;do{Application.DoEvents();Thread.Sleep(1);}while(Environment.TickCount64<end);}
            Pump();
            var label=area.RectangleToScreen(area.ResolutionBounds);
            var point=new Point(label.Left+label.Width/2,label.Top+label.Height/2);
            void Click(Control receiver,Point screenPoint,bool rightButton)
            {
                var local=receiver.PointToClient(screenPoint);
                var coordinates=(IntPtr)unchecked((local.Y<<16)|(local.X&0xffff));
                if(!PostMessage(receiver.Handle,rightButton?0x204u:0x201u,(IntPtr)(rightButton?2:1),coordinates)||
                    !PostMessage(receiver.Handle,rightButton?0x205u:0x202u,IntPtr.Zero,coordinates))
                    throw new Exception("Could not post a click");
                Pump();
            }
            void RequireMenu(ContextMenuStrip visible,ContextMenuStrip hidden)
            {
                if(!visible.Visible||hidden.Visible||visible.Left!=label.Right+1)
                    throw new Exception($"Menu switch or gap failed: expected {label.Right+1}, actual {visible.Bounds}, visible {visible.Visible}/{hidden.Visible}, work {work}, label {label}, preferred {visible.GetPreferredSize(Size.Empty)}, current label {area.RectangleToScreen(area.ResolutionBounds)}");
            }
            try
            {
                Pump();
                Click(area,point,true);RequireMenu(right,left);
                Click(area,point,false);RequireMenu(left,right);
                Click(area,point,true);RequireMenu(right,left);
                Click(area,point,false);RequireMenu(left,right);
                var expected=ResolutionPresets.FitRatio(area.CaptureArea.Width,16,9);
                left.Items[3].PerformClick();
                if(area.CaptureArea.Size!=expected)throw new Exception($"Aspect ratio result was {area.CaptureArea.Size}; expected {expected}");
            }
            finally{right.Close();left.Close();}
        });
        Check("Continuous drag paints before mouse-up / header-only invalidation / duplicate moves suppressed",()=>
        {
            using var area=new AreaForm(new Rectangle(80,120,320,180));area.Show();Application.DoEvents();using var probe=new PaintProbe(area.Handle);
            area.RefreshVisual(true);area.Update();probe.Regions.Clear();int changes=0;area.AreaChanged+=r=>changes++;
            Set(area,"dragging",true);var start=area.Location;int firstPaint=probe.Paints;
            for(int i=1;i<=80;i++)
            {
                Call(area,"MoveWindowTo",new Point(start.X+i,start.Y+i%8));Call(area,"Notify");
                if(!area.Visible||area.CaptureArea.Size!=new Size(320,180))throw new Exception("Overlay disappeared or resized");
            }
            if(probe.Paints-firstPaint<80||changes!=80)throw new Exception($"Drag rendering deferred: {probe.Paints-firstPaint} paints, {changes} changes");
            int before=probe.Paints;Call(area,"Notify");if(probe.Paints!=before||changes!=80)throw new Exception("Unchanged move triggered repaint/event");
            probe.Regions.Clear();area.RecordingTime="00:00:01";area.Locked=true;area.RefreshVisual(true);probe.Regions.Clear();area.RecordingTime="00:00:02";area.RefreshVisual(true);
            if(probe.Regions.Count==0||probe.Regions.Any(r=>r.Bottom>30))throw new Exception("Clock update repainted the body");
            int stable=probe.Paints;for(int i=0;i<10;i++)area.RefreshVisual(true);if(probe.Paints!=stable)throw new Exception("Unchanged visual state repainted");
            File.WriteAllText(Path.Combine(directory,"paint-counts.json"),JsonSerializer.Serialize(new{Moves=80,PaintsDuringMovement=before-firstPaint,AreaChanges=changes,ClockRegions=probe.Regions.Select(r=>new{r.Left,r.Top,r.Right,r.Bottom})},new JsonSerializerOptions{WriteIndented=true}));Set(area,"dragging",false);area.Close();
        });
        Check("Arrow movement / Shift resize / recording clamp and save lock / resize redraw",()=>
        {
            using var area=new AreaForm(new Rectangle(80,120,320,180));area.Show();Application.DoEvents();
            void Key(Keys key){typeof(Control).GetMethod("OnKeyDown",Flags)!.Invoke(area,new object[]{new KeyEventArgs(key)});typeof(Control).GetMethod("OnKeyUp",Flags)!.Invoke(area,new object[]{new KeyEventArgs(key&Keys.KeyCode)});}
            Key(Keys.Right);if(area.CaptureArea.X!=81)throw new Exception("Arrow step changed");Key(Keys.Shift|Keys.Right);if(area.CaptureArea.Width!=321)throw new Exception("Shift resize changed");
            area.Locked=true;area.MovementBounds=new Rectangle(80,120,322,180);Key(Keys.Right);if(area.CaptureArea.X!=81||area.CaptureArea.Width!=321)throw new Exception("Recording clamp/size changed");
            Key(Keys.Shift|Keys.Right);if(area.CaptureArea.Width!=321)throw new Exception("Recording allowed resize");area.MovementLocked=true;var before=area.CaptureArea;Key(Keys.Left);if(area.CaptureArea!=before)throw new Exception("Save lock ignored");
            area.SetArea(new Rectangle(90,130,400,240));if(area.CaptureArea!=new Rectangle(90,130,400,240))throw new Exception("Explicit resize geometry");area.RefreshVisual(true);area.Close();
        });
        Check("Permanent empty preset / protected actions / deletion resets selection / no placeholder in INI or editor",()=>
        {
            var settings=new Settings(Path.Combine(directory,"placeholder.ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};settings.Presets["One"]=new(80,120,320,180);settings.Presets["Two"]=new(100,150,600,448);
            using var form=new MainForm(settings,preview:true);form.ShowInTaskbar=false;form.Show();Application.DoEvents();
            T Field<T>(string name)=>(T)typeof(MainForm).GetField(name,Flags)!.GetValue(form)!;
            var combo=Field<ComboBox>("presets");var actions=Field<FlowLayoutPanel>("presetActions").Controls.OfType<Button>().ToArray();
            if(combo.Items.Count!=3||combo.SelectedIndex!=0||combo.Items[0]?.ToString()!=AreaPresets.EmptyLabel||combo.Items[0] is string||actions[1].Enabled||actions[2].Enabled)throw new Exception("Empty item not fixed/protected");
            var area=settings.Area;Call(form,"LoadPreset");Call(form,"DeletePreset");Call(form,"RenamePreset");if(settings.Presets.Count!=2||settings.Area!=area)throw new Exception("Empty item performed an action");
            combo.SelectedItem="One";Call(form,"DeletePreset");if(combo.SelectedIndex!=0||settings.Presets.ContainsKey("One")||combo.Items[0]?.ToString()!=AreaPresets.EmptyLabel)throw new Exception("Delete did not reset to empty item");
            using var editor=new PresetEditorForm(settings.Presets);if(editor.Areas.Items.Count!=1||editor.Result.ContainsKey(AreaPresets.EmptyLabel)||new Settings(settings.ConfigPath).Presets.Count!=1)throw new Exception("Placeholder persisted as an area");
            form.Close();
        });
        File.WriteAllText(Path.Combine(directory,"area-paint-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
}
