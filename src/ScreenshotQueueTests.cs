using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class ScreenshotQueueTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,Flags)!.GetValue(o)!;
    static void PumpUntil(Func<bool> done)
    {var end=DateTime.UtcNow.AddSeconds(20);while(!done()&&DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(3);}if(!done())throw new Exception("Timed out");}
    static void Pump(Task task){PumpUntil(()=>task.IsCompleted);task.GetAwaiter().GetResult();}
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action test){try{L.Load("ko-KR");test();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});Environment.ExitCode=1;}File.WriteAllText(Path.Combine(directory,"screenshot-queue-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Left+30,Screen.PrimaryScreen.Bounds.Top+40,32,24),OutputFolder=Path.Combine(directory,name),ScreenshotDateFormat="None",StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        ScreenshotRequest Request(int n)=>new(new Rectangle(0,0,1,1),IntPtr.Zero,"DesktopDuplication",false,directory,"PNG",90,444,Prefix:"scr_"+n);
        Check("128MB admits 16 FHD / 4 UHD raw images; capacity returns; oversized request refused",()=>
        {
            foreach(var size in new[]{new Size(1920,1080),new Size(3840,2160)})
            {
                var queue=new ScreenshotSaveQueue();long bytes=(long)size.Width*size.Height*4;int count=size.Width==1920?16:4;var leases=new List<ScreenshotSaveQueue.Lease>();
                try{for(int i=0;i<count;i++)leases.Add(queue.TryReserve(bytes,128)??throw new Exception("Expected capacity"));if(queue.TryReserve(bytes,128)!=null||queue.PendingCount!=count||queue.UsedBytes!=bytes*count)throw new Exception("Budget exceeded");}
                finally{foreach(var lease in leases)lease.Dispose();}
                if(queue.PendingCount!=0||queue.UsedBytes!=0)throw new Exception("Leak");
            }
            if(new ScreenshotSaveQueue().TryReserve(17L*1024*1024,16)!=null)throw new Exception("Oversized admitted");
        });
        Check("Small images bounded by 64 requests; lowered memory limit waits for outstanding reservations",()=>
        {
            var queue=new ScreenshotSaveQueue();var leases=new List<ScreenshotSaveQueue.Lease>();
            try{for(int i=0;i<64;i++)leases.Add(queue.TryReserve(4,128)!);if(queue.TryReserve(4,128)!=null)throw new Exception("Request count bound");}
            finally{foreach(var l in leases)l.Dispose();}
            using var large=queue.TryReserve(32L*1024*1024,128);if(queue.TryReserve(4,16)!=null)throw new Exception("Lowered limit ignored");
        });
        Check("FIFO serialized save / per-image errors do not stop later saves / memory released",()=>
        {
            using var entered=new ManualResetEventSlim();using var release=new ManualResetEventSlim();var order=new List<int>();int active=0,max=0;
            var queue=new ScreenshotSaveQueue((r,p,t)=>{int id=p[0];int current=Interlocked.Increment(ref active);max=Math.Max(max,current);try{if(id==1){entered.Set();if(!release.Wait(15000))throw new Exception("Release timeout");}lock(order)order.Add(id);if(id==2)throw new IOException("save failed");return "file"+id;}finally{Interlocked.Decrement(ref active);}});
            var tasks=new List<Task<string>>();
            try
            {
                for(int i=1;i<=3;i++){var lease=queue.TryReserve(4,128)!;tasks.Add(queue.Enqueue(lease,Request(i),new byte[]{(byte)i,0,0,255},DateTime.Now));}
                if(!entered.Wait(5000)||tasks.Any(t=>t.IsCompleted)||queue.PendingCount!=3)throw new Exception("Queue not held");
            }
            finally{release.Set();}
            tasks[0].GetAwaiter().GetResult();try{tasks[1].GetAwaiter().GetResult();throw new Exception("Failure swallowed");}catch(IOException){}
            tasks[2].GetAwaiter().GetResult();if(!order.SequenceEqual(new[]{1,2,3})||max!=1||queue.UsedBytes!=0||queue.PendingCount!=0)throw new Exception("Ordering/leak");
        });
        Check("Cancel or acquisition failure returns unused reservation",()=>
        {
            var queue=new ScreenshotSaveQueue();using(var lease=queue.TryReserve(1024,16)){if(queue.PendingCount!=1)throw new Exception("Reserve");}if(queue.PendingCount!=0)throw new Exception("Unused reservation leaked");
            using var form=new MainForm(Config("capture-error"),preview:true);form.Show();form.ScreenshotFrameSource=_=>throw new IOException("queue capture error");
            // Suppress the expected error dialog while testing resource cleanup.
            using var timer=new System.Windows.Forms.Timer{Interval=20};timer.Tick+=(s,e)=>{foreach(var f in Application.OpenForms.Cast<Form>().Where(f=>f!=form).ToArray())f.Close();};timer.Start();
            Field<CameraButton>(form,"screenshot").PerformClick();Pump(form.ScreenshotTask!);if(form.screenshotSaves.PendingCount!=0||Field<bool>(form,"capturingScreenshot"))throw new Exception("Capture failure leaked");form.Close();
        });
        Check("Next capture accepted before slow save completes; request settings and image pixels retained; close waits",()=>
        {
            var settings=Config("overlap");using var entered=new ManualResetEventSlim();using var release=new ManualResetEventSlim();using var form=new MainForm(settings,preview:true);form.Show();Application.DoEvents();int captures=0,saves=0;
            form.ScreenshotFrameSource=r=>{int n=++captures;var p=new byte[r.Area.Width*r.Area.Height*4];for(int i=0;i<p.Length;i+=4){p[i]=(byte)(20*n);p[i+1]=80;p[i+2]=150;p[i+3]=255;}return p;};
            form.screenshotSaves=new ScreenshotSaveQueue((r,p,t)=>{if(Interlocked.Increment(ref saves)==1){entered.Set();if(!release.Wait(15000))throw new Exception("Save release timeout");}return ScreenshotService.Save(r,p,t);});
            var camera=Field<CameraButton>(form,"screenshot");Task? first=null,second=null;
            try
            {
                camera.PerformClick();first=form.ScreenshotTask;PumpUntil(()=>!Field<bool>(form,"capturingScreenshot")&&entered.IsSet);
                if(first!.IsCompleted||!camera.Enabled)throw new Exception("Camera still locked by saving");
                settings.ScreenshotFormat="JPG";settings.ScreenshotPrefix="second_";camera.PerformClick();second=form.ScreenshotTask;PumpUntil(()=>captures==2&&!Field<bool>(form,"capturingScreenshot"));
                if(form.screenshotSaves.PendingCount!=2||second!.IsCompleted)throw new Exception("Next capture not queued");
                form.Close();if(form.IsDisposed)throw new Exception("Closed with unsaved images");
            }
            finally{release.Set();}
            Pump(first!);Pump(second!);if(form.screenshotSaves.PendingCount!=0)throw new Exception("Pending jobs");
            using var png=new Bitmap(Path.Combine(settings.OutputFolder,"scr.png"));if(png.GetPixel(0,0).B!=20||!File.Exists(Path.Combine(settings.OutputFolder,"second_.jpg")))throw new Exception("Pixels/settings/naming changed");form.Close();
        });
        Check("An older save completion never releases a newer active capture",()=>
        {
            using var firstSaved=new ManualResetEventSlim();using var releaseSave=new ManualResetEventSlim();using var secondEntered=new ManualResetEventSlim();using var releaseCapture=new ManualResetEventSlim();
            using var form=new MainForm(Config("race"),preview:true);form.Show();int captures=0;
            form.ScreenshotFrameSource=r=>{if(Interlocked.Increment(ref captures)==2){secondEntered.Set();if(!releaseCapture.Wait(15000))throw new Exception("Capture timeout");}return new byte[r.Area.Width*r.Area.Height*4];};
            int saves=0;form.screenshotSaves=new ScreenshotSaveQueue((r,p,t)=>{if(Interlocked.Increment(ref saves)==1){firstSaved.Set();if(!releaseSave.Wait(15000))throw new Exception("Save timeout");}return "saved.png";});
            Task? first=null,second=null;var camera=Field<CameraButton>(form,"screenshot");
            try{camera.PerformClick();first=form.ScreenshotTask;PumpUntil(()=>firstSaved.IsSet&&!Field<bool>(form,"capturingScreenshot"));camera.PerformClick();second=form.ScreenshotTask;PumpUntil(()=>secondEntered.IsSet);releaseSave.Set();Pump(first!);if(!Field<bool>(form,"capturingScreenshot")||camera.Enabled)throw new Exception("Older finally unlocked capture");}
            finally{releaseSave.Set();releaseCapture.Set();}
            Pump(second!);form.Close();
        });
        Check("Queue full refuses before reading a frame; accepted image is not replaced",()=>
        {
            var settings=Config("full");var shots=new ScreenshotTestFiles(settings,directory);settings.ScreenshotQueueMemoryMB=16;using var form=new MainForm(settings,preview:true);form.Show();int captured=0;form.ScreenshotFrameSource=r=>{captured++;return new byte[r.Area.Width*r.Area.Height*4];};
            using(var lease=form.screenshotSaves.TryReserve(16L*1024*1024,16))
            {Field<CameraButton>(form,"screenshot").PerformClick();Pump(form.ScreenshotTask!);if(captured!=0||!Field<Label>(form,"status").Text.Contains("16MB"))throw new Exception("Full budget ignored");shots.RequireUnchanged();}
            Field<CameraButton>(form,"screenshot").PerformClick();Pump(form.ScreenshotTask!);if(captured!=1)throw new Exception("Capacity did not recover");shots.RequireNext(settings.ScreenshotFormat);form.Close();
        });
        Check("INI default / valid and invalid values / persistence",()=>
        {
            var settings=Config("ini");
            if(settings.ScreenshotQueueMemoryMB!=256)throw new Exception("Default");
            File.WriteAllText(settings.ConfigPath,"[Recorder]\n");
            if(new Settings(settings.ConfigPath).ScreenshotQueueMemoryMB!=256)throw new Exception("INI fallback");
            settings.ScreenshotQueueMemoryMB=128;settings.Save();
            if(new Settings(settings.ConfigPath).ScreenshotQueueMemoryMB!=128)throw new Exception("Persistence");
            File.WriteAllText(settings.ConfigPath,"[Recorder]\nScreenshotQueueMemoryMB=0\n");
            if(new Settings(settings.ConfigPath).ScreenshotQueueMemoryMB<16)throw new Exception("Invalid value");
        });
        foreach(var language in new[]{"ko-KR","en-US"})Check(language+": settings tab / save and cancel / examples and rendered help",()=>
        {
            var settings=Config("settings-"+language);settings.Language=language;L.Load(language);
            using(var dialog=new EncoderSettingsForm(settings))
            {dialog.Show();dialog.Tabs.SelectedIndex=1;Application.DoEvents();dialog.Pages[1].ScrollControlIntoView(dialog.ScreenshotQueueMemory.Parent!);if(!dialog.ScreenshotQueueMemory.Visible||dialog.ScreenshotQueueMemory.Value!=256||dialog.ScreenshotQueueMemory.Parent!.Controls.OfType<Button>().Single().Tag?.ToString()!="screenshot_queue")throw new Exception("Memory setting placement");dialog.ScreenshotQueueMemory.Value=128;using var bmp=new Bitmap(dialog.Width,dialog.Height);dialog.DrawToBitmap(bmp,new Rectangle(Point.Empty,dialog.Size));bmp.Save(Path.Combine(directory,language+".png"));dialog.SaveValues();if(dialog.DialogResult!=DialogResult.OK||settings.ScreenshotQueueMemoryMB!=128)throw new Exception("Apply");}
            settings.Save(); // Persist the accepted values as the main form does.
            if(new Settings(settings.ConfigPath).ScreenshotQueueMemoryMB!=128)throw new Exception("Save");
            using(var dialog=new EncoderSettingsForm(settings))
            {
                dialog.ResetScreenshotTab();
                if(dialog.ScreenshotQueueMemory.Value!=256)throw new Exception("Reset");
                dialog.Close();
            }
            if(settings.ScreenshotQueueMemoryMB!=128)throw new Exception("Cancel");
            using var help=new HelpService();string doc=help.Read("screenshot_queue","");if(!doc.Contains("FHD")||!doc.Contains("UHD")||!doc.Contains("16")||!doc.Contains("256MB")||!doc.Contains("32MB"))throw new Exception("Examples missing");using var text=HelpService.CreateHelpText(doc);if(text.Text.Contains("**"))throw new Exception("Unrendered help");
        });
    }
}
