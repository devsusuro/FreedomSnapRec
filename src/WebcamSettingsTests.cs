using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class WebcamSettingsTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static void PumpUntil(Func<bool> ready,int seconds=20)
    {
        var until=DateTime.UtcNow.AddSeconds(seconds);while(!ready()&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(10);}if(!ready())throw new TimeoutException("Webcam test timed out");
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{L.Load("ko-KR");action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"webcam-settings-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string n)=>new(Path.Combine(directory,n+".ini"));
        Check("Defaults / INI roundtrip / canceled edits",()=>
        {
            var s=Config("roundtrip");if(s.WebcamSize!=30||s.WebcamPreviewKey!=""||!s.WebcamShowPreview||s.WebcamSaveMode!="Overlay")throw new Exception("Defaults");
            var options=new WebcamOptions("device-id","pixel_format|yuyv422|640|480|30","Separate","TopLeft",45,false,"Alt+F11");options.Apply(s);s.Save();var loaded=new Settings(s.ConfigPath);if(WebcamOptions.From(loaded)!=options)throw new Exception("Roundtrip");
            using(var form=new EncoderSettingsForm(s)){form.WebcamScale.Value=80;form.WebcamSeparate.Checked=false;form.WebcamPreviewKey.SetShortcut("Ctrl+F10");}if(WebcamOptions.From(s)!=options)throw new Exception("Cancel modified settings");
        });
        Check("Catalog parsing and exact input options",()=>
        {
            var devices=WebcamCatalog.ParseDevices("[dshow] \"camera name\" (video)\n[dshow] Alternative name \"stable-id\"\n[dshow] \"mic\" (audio)\n[dshow] Alternative name \"microphone-id\"");if(devices.Length!=1||devices[0].Id!="stable-id")throw new Exception("Device parser");
            devices=WebcamCatalog.ParseDevices("[dshow] \"camera\" (video)\n[dshow] Alternative name \"camera-id\"\n[dshow] \"idle\" (none)\n[dshow] Alternative name \"idle-id\"\n[dshow] \"card\" (audio, video)\n[dshow] Alternative name \"card-id\"");if(!devices.Select(d=>d.Id).SequenceEqual(new[]{"camera-id","card-id"}))throw new Exception("Untyped or combined device parser");
            var formats=WebcamCatalog.ParseFormats("vcodec=mjpeg min s=1280x720 fps=30 max s=1280x720 fps=30\nvcodec=mjpeg min s=1280x720 fps=30 max s=1280x720 fps=30\npixel_format=yuyv422 min s=640x480 fps=15 max s=640x480 fps=30");if(formats.Length!=3)throw new Exception("Format parser");
            var args=new List<string>();WebcamCatalog.AddInputOptions(args,formats[0]);if(!args.SequenceEqual(new[]{"-video_size","1280x720","-framerate","30","-vcodec","mjpeg"}))throw new Exception("Input options");
            var r=new Rectangle(0,0,400,200);if(WebcamCanvas.OverlayBounds(r,"BottomRight",30)!=new Rectangle(280,140,120,60)||WebcamCanvas.OverlayBounds(r,"TopLeft",30).Location!=Point.Empty)throw new Exception("Overlay positions");
        });
        Check("Actual webcam catalog / two input formats / repeated open-close and frame output",()=>
        {
            string ffmpeg=ToolPaths.For(Config("device"),"ffmpeg.exe");var devices=WebcamCatalog.ReadDevices(ffmpeg,CancellationToken.None).GetAwaiter().GetResult();if(devices.Length==0)throw new Exception("No actual webcam");var device=devices[0];var formats=WebcamCatalog.Formats(ffmpeg,device,CancellationToken.None).GetAwaiter().GetResult();if(formats.Length<2)throw new Exception("No actual formats");
            File.WriteAllText(Path.Combine(directory,"actual-formats.json"),JsonSerializer.Serialize(new{device.Name,formats},new JsonSerializerOptions{WriteIndented=true}));
            foreach(var format in new[]{formats.FirstOrDefault(f=>f.Encoding=="mjpeg"&&f.Width==640),formats.FirstOrDefault(f=>f.Encoding=="yuyv422"&&f.Width==640)})
            {
                if(format is null)throw new Exception("Expected MJPG and YUY2 modes");var done=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);string? failed=null;
                using var stream=new WebcamPreviewStream(ffmpeg,device,format,bytes=>done.TrySetResult(bytes),error=>{failed=error;done.TrySetException(new Exception(error));});var frame=done.Task.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();if(frame.Length!=stream.FrameWidth*stream.FrameHeight*4||frame.Where((v,i)=>i%4!=3).Distinct().Count()<20)throw new Exception("Empty frame");stream.Dispose();stream.Completion.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            }
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": live webcam settings layout / resize / local preview shortcut / saving / reopen",()=>
        {
            L.Load(code);var s=Config("ui-"+code);s.Language=code;s.WebcamPreviewKey="Ctrl+Tab";using var form=new EncoderSettingsForm(s);form.Show();Application.DoEvents();int originalWidth=form.Width;form.Tabs.SelectedIndex=2;
            PumpUntil(()=>form.WebcamFormatList.Enabled&&form.WebcamFormatList.Items.Count>1);
            var canvas=(WebcamCanvas)typeof(EncoderSettingsForm).GetField("webcamCanvas",Flags)!.GetValue(form)!;
            try{PumpUntil(()=>canvas.Status.Length==0&&typeof(WebcamCanvas).GetField("image",Flags)!.GetValue(canvas)!=null);}catch(Exception error){throw new Exception("Preview status: "+canvas.Status+" / "+((Label)typeof(EncoderSettingsForm).GetField("webcamStatus",Flags)!.GetValue(form)!).Text,error);}
            if(form.Width<=originalWidth||form.Tabs.TabPages[2].Text!=L.T("tabs.webcam")||form.Tabs.TabPages.Count!=11)throw new Exception("Tab width/order");
            var msg=Message.Create(form.Handle,0x100,(IntPtr)Keys.Tab,IntPtr.Zero);typeof(EncoderSettingsForm).GetMethod("ProcessCmdKey",Flags)!.Invoke(form,[msg,Keys.Control|Keys.Tab]);if(form.WebcamDisplay.Checked)throw new Exception("Ctrl+Tab preview toggle");form.WebcamDisplay.Checked=true;
            form.WebcamSeparate.Checked=true;form.WebcamScale.Value=55;form.WebcamFormatList.SelectedIndex=1;try{PumpUntil(()=>canvas.Status.Length==0&&typeof(WebcamCanvas).GetField("image",Flags)!.GetValue(canvas)!=null);}catch(Exception error){throw new Exception("Preview status: "+canvas.Status+" / "+((Label)typeof(EncoderSettingsForm).GetField("webcamStatus",Flags)!.GetValue(form)!).Text,error);}
            using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(directory,"webcam-settings-"+code+".png"));}
            form.Tabs.SelectedIndex=0;Application.DoEvents();if(form.Width!=originalWidth)throw new Exception("Width restore");form.SaveValues();
            if(new Settings(s.ConfigPath).WebcamSize==55)throw new Exception("Webcam options were written before an explicit save");
            s.Save();var loaded=new Settings(s.ConfigPath);if(loaded.WebcamSaveMode!="Separate"||loaded.WebcamSize!=55||loaded.WebcamDevice.Length==0||loaded.WebcamFormat.Length==0||loaded.WebcamPreviewKey!="Ctrl+Tab")throw new Exception("Saved webcam controls");
        });
        Check("Toolbar webcam context menu / device list / selection persistence / no audio gain",()=>
        {
            var s=Config("toolbar");using var main=new MainForm(s,preview:true);main.Show();main.WebcamProbe=()=>true;main.DetectWebcam();Application.DoEvents();var inputs=(Dictionary<string,Control>)typeof(MainForm).GetField("inputs",Flags)!.GetValue(main)!;var menu=inputs["Webcam"].ContextMenuStrip!;menu.Show(main,new Point(20,20));
            PumpUntil(()=>menu.Items.Count>2&&menu.Items[2].Enabled);
            if(menu.Items[0].Text!=L.T("webcam.menu")||menu.Items.OfType<ToolStripControlHost>().Any())throw new Exception("Webcam menu composition");
            var before=new Settings(s.ConfigPath).WebcamDevice;
            ((ToolStripMenuItem)menu.Items[2]).PerformClick();menu.Close();
            if(s.WebcamDevice.Length==0||new Settings(s.ConfigPath).WebcamDevice!=before)
                throw new Exception("Selected device should change in memory before saving");
            typeof(MainForm).GetMethod("SaveSettings",Flags)!.Invoke(main,null);
            if(new Settings(s.ConfigPath).WebcamDevice!=s.WebcamDevice)throw new Exception("Selected device not saved");
            main.Close();
        });
        Check("Shift+arrow repeat accelerates while tap remains one pixel",()=>
        {
            using var area=new AreaForm(new Rectangle(100,100,300,200));var bounds=area.CaptureArea;typeof(AreaForm).GetMethod("OnKeyDown",Flags)!.Invoke(area,[new KeyEventArgs(Keys.Shift|Keys.Right)]);if(area.CaptureArea.Width!=bounds.Width+1)throw new Exception("Tap");
            var held=(System.Diagnostics.Stopwatch)typeof(AreaForm).GetField("held",Flags)!.GetValue(area)!;Thread.Sleep(700);var timer=(System.Windows.Forms.Timer)typeof(AreaForm).GetField("moveTimer",Flags)!.GetValue(area)!;int before=area.CaptureArea.Width;typeof(System.Windows.Forms.Timer).GetMethod("OnTick",Flags)!.Invoke(timer,[EventArgs.Empty]);if(area.CaptureArea.Width-before<=1)throw new Exception("No resize acceleration");typeof(AreaForm).GetMethod("OnKeyUp",Flags)!.Invoke(area,[new KeyEventArgs(Keys.Right)]);
        });
    }
}
