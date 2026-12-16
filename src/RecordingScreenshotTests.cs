using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class RecordingScreenshotTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    sealed class Backend : ScreenshotCaptureWorker.IBackend
    {
        internal int Screens,Normals,Opens,Closes;internal bool Fail;internal ScreenshotRequest? Last;
        internal static byte[] Pixels(ScreenshotRequest r){var p=new byte[r.Area.Width*r.Area.Height*4];for(int i=0;i<p.Length;i+=4){p[i]=(byte)(i/4%251);p[i+1]=90;p[i+2]=30;}return p;}
        public byte[] ScreenSnapshot(ScreenshotRequest r,byte[]? buffer=null){Last=r;Screens++;if(Fail)throw new IOException("GDI fixture failure");return Pixels(r);}
        public byte[] Normal(ScreenshotRequest r,byte[]? buffer=null){Last=r;Normals++;return Pixels(r);}
        public byte[]? WindowSnapshot(ScreenshotRequest r,ref byte[]? buffer){Last=r;return r.Window==IntPtr.Zero?null:Pixels(r);}
        public ScreenshotCaptureWorker.ISession Open(ScreenshotRequest r){Last=r;Opens++;return new Session(this);}
        sealed class Session(Backend owner):ScreenshotCaptureWorker.ISession
        {public int Read(ScreenshotRequest request,byte[] p,int wait,long after){Pixels(request).CopyTo(p,0);return 1;}public void Dispose(){owner.Closes++;}}
    }
    static void Pump(Task task){var end=DateTime.UtcNow.AddSeconds(15);while(!task.IsCompleted&&DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(3);}if(!task.IsCompleted)throw new Exception("Timeout");task.GetAwaiter().GetResult();}
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"recording-screenshot-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        foreach(string mode in new[]{"Normal","Speed"})foreach(bool paused in new[]{false,true})Check($"Main recording desktop route / PNG exact pixels / JPG / cursor / {mode} paused={paused}",()=>
        {
            var folder=Path.Combine(directory,mode+paused);var a=new Rectangle(Screen.PrimaryScreen!.Bounds.Left+100,Screen.PrimaryScreen.Bounds.Top+150,127,65);
            var s=new Settings(Path.Combine(directory,mode+paused+".ini")){Area=a,RectangleArea=a,CaptureTarget="Rectangle",CaptureApi="DesktopDuplication",ScreenshotProcessingMode=mode,ScreenshotCursor=true,OutputFolder=folder,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",ActiveWindowScreenshotKey=""};
            var shots=new ScreenshotTestFiles(s,folder);folder=s.OutputFolder;
            using var form=new MainForm(s,preview:true);form.Show();
            var field=typeof(MainForm).GetField("screenshotCapture",Flags)!;((ScreenshotCaptureWorker)field.GetValue(form)!).Dispose();var backend=new Backend();field.SetValue(form,new ScreenshotCaptureWorker(backend));
            using var recording=new RecordingSession(s);typeof(MainForm).GetField("session",Flags)!.SetValue(form,recording);typeof(RecordingSession).GetProperty("Active")!.SetValue(recording,true);typeof(RecordingSession).GetProperty("Paused")!.SetValue(recording,paused);
            try
            {
                foreach(var format in new[]{"PNG","JPG"})
                {
                    s.ScreenshotFormat=format;s.ScreenshotQuality=100;
                    typeof(MainForm).GetMethod("RequestScreenshot",Flags)!.Invoke(form,null);Pump(form.ScreenshotTask!);
                    if(backend.Screens!=(format=="PNG"?1:2)||backend.Normals!=0||backend.Opens!=0||backend.Last is not {Cursor:true,CaptureApi:"DesktopDuplication"})throw new Exception("Wrong acquisition route");
                    shots.RequireNext(format);
                    var files=Directory.GetFiles(folder,"*."+format.ToLowerInvariant());if(files.Length!=1)throw new Exception("Missing file");
                    using var image=new Bitmap(files[0]);if(image.Size!=a.Size||backend.Last.Area!=a)throw new Exception("Area changed");
                    if(format=="PNG")for(int y=0;y<a.Height;y++)for(int x=0;x<a.Width;x++){var c=image.GetPixel(x,y);if(c.R!=30||c.G!=90||c.B!=(y*a.Width+x)%251)throw new Exception("PNG altered original RGB");}
                }
                typeof(RecordingSession).GetProperty("Active")!.SetValue(recording,false);typeof(MainForm).GetMethod("RequestScreenshot",Flags)!.Invoke(form,null);Pump(form.ScreenshotTask!);
                if(backend.Screens!=2||(mode=="Normal"?backend.Normals!=1:backend.Opens!=1))throw new Exception("Idle route not restored");
                shots.RequireNext(s.ScreenshotFormat);
            }
            finally{typeof(RecordingSession).GetProperty("Active")!.SetValue(recording,false);form.Close();}
        });
        Check("GDI failure propagated and later screenshot recovers; release acknowledged; WGC unchanged",()=>
        {
            var b=new Backend();using var w=new ScreenshotCaptureWorker(b);var r=new ScreenshotRequest(new Rectangle(10,20,16,16),IntPtr.Zero,"DesktopDuplication",false,directory,"PNG",90,444,ProcessingMode:"Speed");
            w.ReadAsync(r).GetAwaiter().GetResult();w.ReleaseSession();if(b.Closes!=1)throw new Exception("Release race");
            b.Fail=true;try{w.ReadAsync(r,true).GetAwaiter().GetResult();throw new Exception("Error swallowed");}catch(IOException e)when(e.Message=="GDI fixture failure"){}
            b.Fail=false;w.ReadAsync(r,true).GetAwaiter().GetResult();w.ReadAsync(r with{CaptureApi="WindowsGraphicsCapture"},true).GetAwaiter().GetResult();if(b.Screens!=2||b.Opens!=2)throw new Exception("Recovery/WGC");
        });
    }
}
