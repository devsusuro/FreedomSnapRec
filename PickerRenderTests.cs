using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class PickerRenderTests
{
    const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    static void Raise(object o,string method,object args)=>o.GetType().GetMethod(method,Flags)!.Invoke(o,new[]{args});
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,Flags)!.GetValue(o)!;
    sealed class IsolateMouse(IntPtr window):IMessageFilter,IDisposable
    {
        internal void Start()=>Application.AddMessageFilter(this);
        public bool PreFilterMessage(ref Message message)=>message.HWnd==window&&message.Msg==0x200;
        public void Dispose()=>Application.RemoveMessageFilter(this);
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);L.Load("ko-KR");var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"picker-render-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config()=>new(Path.Combine(directory,"test.ini"));
        byte[] Pixels(int w,int h){var b=new byte[w*h*4];for(int y=0;y<h;y++)for(int x=0;x<w;x++){int i=(y*w+x)*4;b[i]=(byte)(x*7+y*3);b[i+1]=(byte)(x+y*5);b[i+2]=(byte)(x*3+y);b[i+3]=255;}return b;}
        Check("200ms only once; fixed logical speed independent of sampling/paint frequency",()=>
        {
            if(FrozenSelectionForm.RepeatsDue(199)!=0||FrozenSelectionForm.RepeatsDue(200)!=1||FrozenSelectionForm.RepeatsDue(209)!=1||FrozenSelectionForm.RepeatsDue(210)!=2)throw new Exception("10ms repeat boundary");
            using var desktop=new FrozenDesktop(new Rectangle(0,0,2000,800),Pixels(2000,800));
            int Run(bool frequent){using var p=new FrozenSelectionForm(desktop,Config(),false);long t=0;p.MotionClock=()=>t;p.SetPointer(new Point(100,100));p.HandleKey(Keys.Enter);p.HandleKey(Keys.Right);if(p.Selection.Width!=2)throw new Exception("Immediate step");t=199;p.SynchronizeMotion(t);if(p.Selection.Width!=2)throw new Exception("Initial wait");if(frequent)for(t=200;t<=450;t++)p.SynchronizeMotion(t);else{t=450;p.SynchronizeMotion(t);}int width=p.Selection.Width;t=450;Raise(p,"OnKeyUp",new KeyEventArgs(Keys.Right));t=1500;p.RefreshPreview();if(p.Selection.Width!=width)throw new Exception("Movement after release");return width;}
            int a=Run(true),b=Run(false);if(a!=28||a!=b)throw new Exception($"Sample-dependent motion: {a}/{b}");
        });
        Check("Locks and desktop edge consume elapsed steps without accumulating a jump",()=>
        {
            using var d=new FrozenDesktop(new Rectangle(-300,0,640,480),Pixels(640,480));using var p=new FrozenSelectionForm(d,Config(),false);long t=0;p.MotionClock=()=>t;p.SetPointer(new Point(0,100));p.HandleKey(Keys.Enter);p.HandleKey(Keys.X);p.HandleKey(Keys.Right);t=500;p.SynchronizeMotion(t);if(p.Selection.Width!=1)throw new Exception("Locked movement");p.HandleKey(Keys.X);t=510;p.SynchronizeMotion(t);if(p.Selection.Width!=2)throw new Exception("Unlock jump");t=30000;p.SynchronizeMotion(t);if(p.Selection.Right!=340)throw new Exception("Clamp");Raise(p,"OnKeyUp",new KeyEventArgs(Keys.Right));p.HandleKey(Keys.Left);if(p.Selection.Right!=339)throw new Exception("Edge debt");
        });
        Check("Partial repaint equals full repaint: old crosshairs, selection and opposite-corner panel leave no trails",()=>
        {
            using var d=new FrozenDesktop(new Rectangle(0,0,800,600),Pixels(800,600));using var p=new FrozenSelectionForm(d,Config(),false);p.CreateControl();p.SetPointer(new Point(70,80));p.RefreshPreview();
            using var incremental=new Bitmap(800,600,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            void Paint(Bitmap image,Region? clip=null){using var g=Graphics.FromImage(image);if(clip!=null)g.SetClip(clip,System.Drawing.Drawing2D.CombineMode.Replace);Raise(p,"OnPaint",new PaintEventArgs(g,new Rectangle(0,0,800,600)));}
            Paint(incremental);p.HandleKey(Keys.Enter);
            int n=0;foreach(var point in new[]{new Point(700,500),new Point(500,60),new Point(30,500),new Point(300,250),new Point(301,251)})
            {
                p.SetPointer(point);using var damage=p.PreviewDamage();p.RefreshPreview();Paint(incremental,damage);using var complete=new Bitmap(800,600,System.Drawing.Imaging.PixelFormat.Format32bppRgb);Paint(complete);
                for(int y=0;y<600;y++)for(int x=0;x<800;x++)if(incremental.GetPixel(x,y).ToArgb()!=complete.GetPixel(x,y).ToArgb()){incremental.Save(Path.Combine(directory,"partial-failure.png"));complete.Save(Path.Combine(directory,"full-failure.png"));throw new Exception($"Trail at {x},{y} after {point}");}
                if(n++==1)incremental.Save(Path.Combine(directory,"partial-preview.png"));
            }
        });
        Check("Accept uses latest logical position even before next preview; crop contains only frozen source pixels",()=>
        {
            using var d=new FrozenDesktop(new Rectangle(0,0,640,480),Pixels(640,480));using var p=new FrozenSelectionForm(d,Config(),false);long t=0;p.MotionClock=()=>t;p.SetPointer(new Point(30,40));p.HandleKey(Keys.Enter);p.HandleKey(Keys.Right);t=250;p.HandleKey(Keys.Enter);if(p.SelectedArea!=new Rectangle(30,40,8,1))throw new Exception("Stale selection");var pixels=d.Crop(p.SelectedArea);if(pixels.Length!=8*4||pixels[0]!=d.Pixels[(40*640+30)*4])throw new Exception("Wrong frozen crop");if(Field<System.Windows.Forms.Timer>(p,"repeat").Enabled||Field<System.Windows.Forms.Timer>(p,"previewTimer").Enabled)throw new Exception("Timer after finish");
        });
        foreach(int paintDelay in new[]{0,80})Check($"Real message loop: {paintDelay}ms paint, elapsed-time speed and queued key release",()=>
        {
            var cursor=Cursor.Position;try
            {
                var bounds=Screen.PrimaryScreen!.Bounds;using var d=new FrozenDesktop(bounds,Pixels(bounds.Width,bounds.Height));using var p=new FrozenSelectionForm(d,Config(),false);using var mouseIsolation=new IsolateMouse(p.Handle);mouseIsolation.Start();long started=0,posted=0;int stopped=0,paints=0;bool released=false,stable=false;Task? release=null;using var probe=new System.Windows.Forms.Timer{Interval=16};
                var events=new List<string>();p.MouseMove+=(_,e)=>events.Add($"move at{Environment.TickCount64-started} mouse{e.Location} selection{p.Selection} input{Field<long?>(p,"inputTime")-started} warp{Field<long>(p,"lastCursorWarp")-started}");p.KeyUp+=(_,_)=>events.Add($"up at{Environment.TickCount64-started} selection{p.Selection} input{Field<long?>(p,"inputTime")-started}");p.FormClosed+=(_,_)=>File.WriteAllLines(Path.Combine(directory,$"events-{paintDelay}.txt"),events);
                p.Paint+=(s,e)=>{paints++;if(paintDelay>0)Thread.Sleep(paintDelay);};
                p.Shown+=(s,e)=>{p.SetPointer(bounds.Location+new Size(100,100));p.HandleKey(Keys.Enter);started=Environment.TickCount64;p.HandleKey(Keys.Right);IntPtr handle=p.Handle;release=Task.Run(()=>{Thread.Sleep(400);Interlocked.Exchange(ref posted,Environment.TickCount64);PostMessage(handle,0x101,(IntPtr)Keys.Right,IntPtr.Zero);});probe.Start();};
                probe.Tick+=(s,e)=>{if(Environment.TickCount64-started>3000){p.Close();return;}if(Field<Keys>(p,"direction")==Keys.None){if(!released){released=true;stopped=p.Selection.Width;}else{stable=stopped==p.Selection.Width;p.HandleKey(Keys.Escape);}}};
                Application.Run(p);probe.Stop();release?.GetAwaiter().GetResult();long elapsed=posted-started;long expected=2+FrozenSelectionForm.RepeatsDue(elapsed);var metric=new{paintDelay,elapsed,expected,actual=stopped,paints,released,stable};File.WriteAllText(Path.Combine(directory,$"throughput-{paintDelay}.json"),JsonSerializer.Serialize(metric,new JsonSerializerOptions{WriteIndented=true}));if(!released||!stable||Math.Abs(stopped-expected)>1)throw new Exception(JsonSerializer.Serialize(metric));
            }
            finally{Cursor.Position=cursor;}
        });
    }
}

