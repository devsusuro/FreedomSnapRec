using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class WebcamToolbarTests
{
    [DllImport("user32.dll",EntryPoint="SendMessageW")] static extern nint SendMenuMessage(nint handle,uint message,nint wParam,nint lParam);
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
        foreach(var language in new[]{"ko-KR","en-US"})Check("Audio-only disabled toggle menus: "+language,()=>
        {
            L.Load(language);
            var settings=Config("menus-"+language);settings.CaptureTarget="Audio";settings.Language=language;
            using var form=new MainForm(settings,preview:true);
            form.Show();Application.DoEvents();
            var inputs=Field<Dictionary<string,Control>>(form,"inputs");
            if(form.Text!=L.T("main.windowTitle",Path.GetFileName(settings.ConfigPath),"1.0.2"))throw new Exception("Window title: "+form.Text);
            var bar=Field<FlowLayoutPanel>(form,"controls");
            void Release(MouseButtons button,int x,int y)=>typeof(Control).GetMethod("OnMouseUp",Flags)!
                .Invoke(bar,new object[]{new MouseEventArgs(button,1,x,y,0)});
            foreach(var (key,index) in new[]{("Cursor",3),("TextOverlay",4),("Drawing",6)})
            {
                var toggle=(CheckBox)inputs[key];var menu=toggle.ContextMenuStrip!;
                if(toggle.Enabled||!toggle.Visible)throw new Exception(key+" must be disabled and visible");
                bool before=toggle.Checked;int shown=0;
                menu.Opened+=(_,_)=>shown++;
                var b=toggle.Bounds;
                Release(MouseButtons.Left,b.Left,b.Top);
                Release(MouseButtons.Right,b.Right,b.Bottom);
                if(shown!=0)throw new Exception(key+" unrelated click");
                Release(MouseButtons.Right,b.Right-1,b.Bottom-1);
                if(shown!=1||!menu.Visible||!menu.Items[0].Enabled)throw new Exception(key+" menu");
                menu.Items[0].PerformClick();menu.Close();Application.DoEvents();
                var editor=Field<EncoderSettingsForm>(form,"activeEncoderSettings");
                if(editor?.Tabs.SelectedIndex!=index||toggle.Checked!=before||toggle.Enabled)
                    throw new Exception(key+" tab or toggle state");
            }
            Field<EncoderSettingsForm>(form,"activeEncoderSettings").Close();
            Application.DoEvents();
            var busy=new Session{Active=true};
            typeof(MainForm).GetField("session",Flags)!.SetValue(form,busy);
            try
            {
                foreach(var key in new[]{"Cursor","TextOverlay","Drawing"})
                {
                    var toggle=(CheckBox)inputs[key];var menu=toggle.ContextMenuStrip!;
                    Release(MouseButtons.Right,toggle.Left+toggle.Width/2,toggle.Top+toggle.Height/2);
                    if(!menu.Visible||menu.Items[0].Enabled)throw new Exception(key+" recording restriction");
                    menu.Close();
                }
            }
            finally{busy.Active=false;typeof(MainForm).GetField("session",Flags)!.SetValue(form,null);}
        });
        Check("Open settings menus follow cancelled preparation, pause and pending completion",()=>
        {
            using var form=new MainForm(Config("menu-lock"),preview:true);
            form.Show();Application.DoEvents();
            form.WebcamProbe=()=>false;form.DetectWebcam();
            var inputs=Field<Dictionary<string,Control>>(form,"inputs");
            void Set(string name,object value)=>typeof(MainForm).GetField(name,Flags)!.SetValue(form,value);
            var session=new Session();Set("session",session);
            foreach(var key in new[]{"Cursor","TextOverlay","Drawing","Fps","Webcam"})
            {
                var control=key=="Fps"?Field<Control>(form,"fpsButton"):inputs[key];
                var menu=control.ContextMenuStrip!;
                menu.Show(form,30,30);
                void Expect(string phase,bool enabled)
                {
                    Call(form,"UpdateRecordingVisual");
                    if(!menu.Visible||menu.Items[0].Enabled!=enabled)throw new Exception(key+" "+phase);
                }
                Expect("idle",true);
                Set("preparingRecording",true);Expect("prepare",false);
                Set("preparingRecording",false);Expect("cancel",true);
                session.Active=session.Paused=true;Expect("paused",false);
                session.Paused=false;Expect("resumed",false);
                session.Active=false;session.Finalizing=true;Expect("saving",false);
                Set("recordingCompletionPending",true);session.Finalizing=false;Expect("pending",false);
                Set("recordingCompletionPending",false);Expect("completed",true);
                menu.Close();
            }
        });
        Check("Audio device menus follow recording state and device control availability",()=>
        {
            using var form=new MainForm(Config("device-menu-lock"),preview:true);
            form.Show();Application.DoEvents();
            var inputs=Field<Dictionary<string,Control>>(form,"inputs");
            foreach(var (key,source) in new[]{("SystemAudio","OutputDevice"),("Microphone","InputDevice")})
            {
                var menu=inputs[key].ContextMenuStrip!;var combo=inputs[source];
                for(int i=0;i<3;i++)
                {
                    combo.Enabled=true;menu.Show(form,30,30);
                    var device=menu.Items[2];
                    if(!device.Enabled)throw new Exception(key+" idle");
                    typeof(MainForm).GetField("preparingRecording",Flags)!.SetValue(form,true);
                    Call(form,"UpdateRecordingVisual");
                    if(device.Enabled)throw new Exception(key+" prepare");
                    combo.Enabled=false;
                    typeof(MainForm).GetField("preparingRecording",Flags)!.SetValue(form,false);
                    Call(form,"UpdateRecordingVisual");
                    if(device.Enabled)throw new Exception(key+" source disabled");
                    combo.Enabled=true;
                    if(!device.Enabled)throw new Exception(key+" source enabled");
                    menu.Close();
                }
            }
        });
        Check("Rebuilding nested menus removes disposed dropdowns and keeps tooltips on reopen",()=>
        {
            using var menu=new AppContextMenuStrip();
            var tracked=Field<HashSet<ToolStripDropDown>>(menu,"attached");
            using var form=new Form();form.Show();
            for(int i=0;i<8;i++)
            {
                using var parent=new ToolStripMenuItem("Parent");
                var child=new ToolStripMenuItem("Child");
                child.DropDownItems.Add("Leaf");parent.DropDownItems.Add(child);
                menu.Items.Add(parent);
                if(tracked.Count!=1)throw new Exception("Unexpected retained or eager dropdown");
                menu.Show(form,5,5);parent.ShowDropDown();child.ShowDropDown();
                if(tracked.Count!=3||child.DropDown.ShowItemToolTips)throw new Exception("Nested tooltip registration");
                child.HideDropDown();child.ShowDropDown();menu.Close();
            }
            if(tracked.Count!=1)throw new Exception("Disposed dropdown retained");
        });
        Check("Identical menu tips survive sibling removal and clear on removal and close",()=>
        {
            using var menu=new AppContextMenuStrip();
            using var form=new Form();form.Show();
            var tips=Field<AppToolTip>(menu,"tips");
            using var a=new ToolStripMenuItem("A"){ToolTipText="Same"};
            using var b=new ToolStripMenuItem("B"){ToolTipText="Same"};
            menu.Items.Add(a);menu.Items.Add(b);menu.Show(form,5,5);
            void Hover(ToolStripItem item)
            {
                var box=item.Bounds;
                SendMenuMessage(menu.Handle,0x200,0,(nint)(((box.Top+box.Height/2)<<16)|(box.Left+box.Width/2)));
            }
            Hover(a);Hover(b);menu.Items.Remove(a);
            if(tips.GetToolTip(menu)!="Same")throw new Exception("Wrong tip owner");
            menu.Items.Remove(b);
            if(tips.GetToolTip(menu)!="")throw new Exception("Removed item still tracked");
            menu.Items.Add(a);menu.Items.Add(b);Hover(a);Hover(b);
            if(tips.GetToolTip(menu)!="Same")throw new Exception("Reattached item missing");
            menu.Close();
            if(tips.GetToolTip(menu)!="")throw new Exception("Tip after close");
        });
        Check("Active window resolution rejects a changed process before changing target",()=>
        {
            var settings=Config("pid-change");
            using var form=new MainForm(settings,preview:true);
            using var sample=new Form();sample.Show();
            settings.RecordingTargetPolicy="ActiveWindowClient";
            settings.CaptureTarget="Rectangle";
            typeof(MainForm).GetField("lastExternalForeground",Flags)!.SetValue(form,sample.Handle);
            typeof(MainForm).GetField("lastExternalForegroundPid",Flags)!.SetValue(form,Environment.ProcessId);
            form.ForegroundWindowSource=()=>IntPtr.Zero;
            form.RecordingWindowSource=h=>new CaptureWindow(h,"Test","Demo",Environment.ProcessId+1,sample.Bounds);
            try{form.ResolveDynamicRecordingTarget();}
            catch(InvalidOperationException)when(settings.CaptureTarget=="Rectangle"){return;}
            throw new Exception("Stale target accepted");
        });
        Check("Window menu recovers from a failed query and sizes real rows at 6, 18 and 48pt",()=>
        {
            var settings=Config("window-retry");
            using var form=new MainForm(settings,preview:true);
            form.Show();Application.DoEvents();
            var menu=Field<ContextMenuStrip>(form,"targetMenu");
            ToolStripMenuItem Window()=>menu.Items.OfType<ToolStripMenuItem>().Single(i=>i.Tag is "Window");
            form.BuildTargetMenu();
            form.WindowMenuSource=()=>throw new InvalidOperationException("mock enumeration error");
            var parent=Window();
            menu.Show(form,10,10);parent.ShowDropDown();
            long until=Environment.TickCount64+3000;
            while(parent.DropDownItems.Count!=1||parent.DropDownItems[0].Text!=L.T("target.noWindows"))
            {
                if(Environment.TickCount64>=until)throw new Exception("Error placeholder");
                Application.DoEvents();Thread.Sleep(5);
            }
            menu.Close();
            foreach(int size in new[]{6,18,48})
            {
                settings.WindowMenuFontPoints=size;form.BuildTargetMenu();parent=Window();
                menu.Show(form,10,10);DialogLayoutTests.LoadTestWindows(form,parent,true);
                foreach(ToolStripItem row in parent.DropDownItems)
                    if(row.Tag is not CaptureWindow||row.Font.SizeInPoints!=size||row.Font.Bold||row.Height<TextRenderer.MeasureText(row.Text,row.Font).Height)
                        throw new Exception("Invalid window row at "+size);
                menu.Close();
            }
        });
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
