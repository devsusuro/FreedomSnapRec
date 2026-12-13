using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class WebcamToolbarTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object value,string name)=>(T)value.GetType().GetField(name,Flags)!.GetValue(value)!;
    static void Call(object value,string name)=>value.GetType().GetMethod(name,Flags)!.Invoke(value,null);
    sealed class Session : IRecordingSession
    {
        public bool Active{get;set;}public bool Paused{get;set;}public bool Finalizing{get;set;}
        public int Frames=>0;public TimeSpan Elapsed=>TimeSpan.FromHours(12);
        public event Action<string>? Message{add{}remove{}}public event Action<bool,string>? Completed{add{}remove{}}
        public void Start(){}public void Stop(){}public void TogglePause(){}public void MoveArea(Rectangle area){}public void Dispose(){}
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action test){try{L.Load("ko-KR");test();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}}
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        Check("Webcam enumeration does not open a streaming device",()=>{_ = WebcamDevices.IsPresent();});
        Check("A saved ON choice can be turned off while webcam discovery is inconclusive",()=>
        {
            var settings=Config("startup-webcam");settings.Webcam=true;
            using var form=new MainForm(settings,preview:true);
            int probes=0;
            form.WebcamProbe=()=>++probes==1?throw new COMException("temporary discovery failure"):true;
            form.DetectWebcam();form.Show();
            var button=(SourceToggle)Field<Dictionary<string,Control>>(form,"inputs")["Webcam"];
            if(!button.Enabled||!button.Checked)throw new Exception("Saved webcam could not be turned off");
            button.Checked=false;
            if(button.Enabled||settings.Webcam)throw new Exception("Unconfirmed webcam could still be enabled or was left on");
            var until=DateTime.UtcNow.AddSeconds(3);
            while(probes<2&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}
            if(probes!=2||!button.Enabled||button.Checked||settings.Webcam)throw new Exception("Retry did not respect manual OFF");
            form.Close();
        });
        Check("Device absent/present/removal/error and audio-only; preview toggle never changes recorder settings",()=>
        {
            var settings=Config("detection");using var form=new MainForm(settings,preview:true);form.Show();Application.DoEvents();
            var inputs=Field<Dictionary<string,Control>>(form,"inputs");var button=(SourceToggle)inputs["Webcam"];
            form.WebcamProbe=()=>false;form.DetectWebcam();if(button.Enabled||button.Checked||!button.HintText.Contains(L.T("webcam.none")))throw new Exception("Absent");
            form.WebcamProbe=()=>true;form.DetectWebcam();if(!button.Enabled||!button.HintText.Contains(L.T("webcam.previewOnly")))throw new Exception("Present/preview notice");
            button.Checked=true;if(!settings.SystemAudio||settings.Microphone||settings.Cursor)throw new Exception("Unrelated recording settings changed");
            form.WebcamProbe=()=>throw new COMException("temporary lookup failure");
            form.DetectWebcam();
            if(!button.Enabled||!button.Checked||!settings.Webcam)throw new Exception("Lookup failure changed a working webcam selection");
            form.WebcamProbe=()=>false;form.DetectWebcam();if(button.Enabled||button.Checked)throw new Exception("Removed while selected");
            form.WebcamProbe=()=>throw new COMException("test");form.DetectWebcam();if(button.Enabled||!button.HintText.Contains(L.T("webcam.unavailable")))throw new Exception("Detection failure");
            form.WebcamProbe=()=>true;form.DetectWebcam();settings.CaptureTarget="Audio";Call(form,"UpdateTargetControls");if(button.Enabled)throw new Exception("Audio-only");
            form.Close();
        });
        foreach(string state in new[]{"idle","recording","paused","saving"})Check("Button order, width, no clipping, clock stable through compact: "+state,()=>
        {
            var settings=Config(state);using var form=new MainForm(settings,preview:true);form.Show();Application.DoEvents();
            form.WebcamProbe=()=>true;form.DetectWebcam();
            var inputs=Field<Dictionary<string,Control>>(form,"inputs");var toolbar=Field<FlowLayoutPanel>(form,"controls");
            int beforeRec=Field<Button>(form,"record").Left;
            var session=new Session{Active=state is "recording" or "paused",Paused=state=="paused",Finalizing=state=="saving"};
            typeof(MainForm).GetField("session",Flags)!.SetValue(form,session);Call(form,"UpdateRecordingVisual");Application.DoEvents();
            if(form.DeviceDpi==96&&(Field<Panel>(form,"pauseHost").Width!=45||Field<Button>(form,"screenshot").Width!=37||Field<Button>(form,"compactButton").Width!=32))throw new Exception("Toolbar dimensions at 96 DPI");
            if(Field<Button>(form,"record").Left!=beforeRec)throw new Exception("REC moved with combined clock");
            Control previous=Field<Button>(form,"screenshot");
            foreach(string key in new[]{"SystemAudio","Microphone","Webcam","Cursor","TextOverlay","Drawing"})
            {
                var control=inputs[key];if(control.Left<previous.Right||control.Left-previous.Right>5)throw new Exception("Order/gap "+key);previous=control;
            }
            if(inputs["Webcam"].Enabled!=(state=="idle"))throw new Exception("Webcam busy state");
            int expanded=form.Width;if(expanded!=635)throw new Exception("Default trim "+expanded);
            for(int i=0;i<2;i++)
            {
                Call(form,"ToggleCompact");Application.DoEvents();
                foreach(Control control in toolbar.Controls)if(control.Visible&&!toolbar.ClientRectangle.Contains(control.Bounds))throw new Exception("Clipped compact "+control.GetType().Name+" "+control.Bounds);
                var compact=Field<Button>(form,"compactButton");
                if(compact.Parent==toolbar||compact.Parent is null||!compact.Parent.ClientRectangle.Contains(compact.Bounds))throw new Exception("Compact button placement");
                int last=toolbar.Controls.Cast<Control>().Where(c=>c.Visible).Max(c=>form.RectangleToClient(c.RectangleToScreen(c.ClientRectangle)).Right);
                if(form.ClientSize.Width-last>24)throw new Exception("Right blank space");
                Call(form,"ToggleCompact");Application.DoEvents();if(form.Width!=expanded||!Field<Button>(form,"infoButton").Visible)throw new Exception("Expanded restore");
            }
            using(var bmp=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bmp,new Rectangle(Point.Empty,form.Size));bmp.Save(Path.Combine(directory,state+".png"));}
            session.Active=false;session.Finalizing=false;form.Close();
        });
        Check("Live scroll tracking updates child positions and supports positions above 32767",()=>
        {
            using var owner=new Form{Size=new Size(400,400)};
            using var panel=new MainSettingsPanel{Dock=DockStyle.Fill,AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false};owner.Controls.Add(panel);
            var marker=new Label{Text="top",Size=new Size(100,30)};panel.Controls.Add(marker);
            for(int i=0;i<150;i++)panel.Controls.Add(new Panel{Size=new Size(100,500)});
            owner.Show();Application.DoEvents();int old=marker.Top;panel.TrackVerticalScroll(40000);
            if(panel.AutoScrollPosition.Y!=-40000||marker.Top!=old-40000)throw new Exception("Tracking did not move content");
            panel.TrackVerticalScroll(100);if(panel.AutoScrollPosition.Y!=-100)throw new Exception("Tracking back");
            panel.TrackVerticalScroll(-1);if(panel.AutoScrollPosition.Y!=0)throw new Exception("Clamp");owner.Close();
        });
        File.WriteAllText(Path.Combine(directory,"webcam-toolbar-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
}
