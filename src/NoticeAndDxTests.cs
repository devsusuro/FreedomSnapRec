using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class NoticeAndDxTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object owner,string name)=>(T)owner.GetType().GetField(name,Flags)!.GetValue(owner)!;
    static object? Call(object owner,string name,params object[] args)=>owner.GetType().GetMethod(name,Flags)!.Invoke(owner,args);
    static void Set(object owner,string name,object value)=>owner.GetType().GetField(name,Flags)!.SetValue(owner,value);
    static void Require(bool ok,string why){if(!ok)throw new IOException(why);}
    static void Wait(Task task){long end=Environment.TickCount64+15000;while(!task.IsCompleted&&Environment.TickCount64<end){Application.DoEvents();Thread.Sleep(10);}Require(task.IsCompleted,"Task timeout");task.GetAwaiter().GetResult();}
    static void CheckLogKey(Control control,Keys key)
    {
        // WinForms combines the simulated key with the test thread's modifier state.
        long start=Environment.TickCount64;
        var initial=Control.ModifierKeys;
        while(Control.ModifierKeys!=Keys.None&&Environment.TickCount64-start<600)
        {
            Application.DoEvents();
            if(control.IsDisposed||Control.ModifierKeys==Keys.None)break;
            Thread.Sleep(10);
        }
        var modifiers=Control.ModifierKeys;
        string Context()=>$"{key}, target={control.GetType().Name}, initial={initial}, modifiers={modifiers}, waitedMs={Environment.TickCount64-start}";
        if(control.IsDisposed||!control.IsHandleCreated||modifiers!=Keys.None)
            throw new IOException($"Log key precondition failed: {Context()}, disposed={control.IsDisposed}, created={control.IsHandleCreated}");
        var message=Message.Create(control.Handle,0x100,(IntPtr)key,IntPtr.Zero);
        if(!control.PreProcessMessage(ref message))
            throw new IOException($"Key not handled: {Context()}, focused={control.Focused}");
    }
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        void Check(string name,Action action)
        {
            var startedUtc=DateTimeOffset.UtcNow;
            try{action();results.Add(new{name,passed=true,startedUtc,endedUtc=DateTimeOffset.UtcNow});}
            catch(Exception e)
            {
                Environment.ExitCode=1;
                results.Add(new{name,passed=false,startedUtc,endedUtc=DateTimeOffset.UtcNow,error=e.ToString()});
            }
            File.WriteAllText(Path.Combine(root,"results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        }
        Settings Config(string name){var s=new Settings(Path.Combine(root,name+".ini")){OutputFolder=root,ToolsFolder=Path.GetFullPath("outputs/FreedomSnapRec/tools"),CaptureTarget="Rectangle",Codec="H264",DirectEncoder="CPU",EncodingMode="Direct",SystemAudio=false,Microphone=false,Webcam=false,Cursor=false,ScreenshotCursor=false,Area=new(40,100,320,240),Mode="화면만"};foreach(string key in Settings.GlobalHotkeyFields)typeof(Settings).GetField(key)!.SetValue(s,"");return s;}
        Check("Current notification is modeless, replaces old message, preserves keys and clears on close",()=>{
            using var main=new MainForm(Config("log"),preview:true);main.Show();Application.DoEvents();int epoch=Field<int>(main,"keyEpoch");
            Call(main,"ShowHotkeyNotice","Error one","first");var log=Field<NotificationForm>(main,"recordingWarningWindow");Require(main.Enabled&&!log.Modal&&log.Visible,"Main disabled/modal log");
            Call(main,"ShowHotkeyNotice","Error two","second");Require(ReferenceEquals(log,Field<NotificationForm>(main,"recordingWarningWindow")),"Created duplicate log");Require(log.Details.Text=="second"&&log.Text=="Error two","Old notification retained");
            Require(Field<int>(main,"keyEpoch")==epoch&&!Field<bool>(main,"editingEncoderSettings")&&(bool)Call(main,"CanInvokeGlobalShortcut",1)!,"Log suspended keys");
            using(var child=new Form{Owner=main})HelpService.ShowText(child,"Child error","from settings");Require(ReferenceEquals(log,Field<NotificationForm>(main,"recordingWarningWindow"))&&log.Details.Text.Contains("from settings"),"Child error opened a separate modal");
            Set(main,"preview",false);main.SetStatus("automatic error",forceDialog:true);Set(main,"preview",true);Require(log.Details.Text.Contains("automatic error"),"Status error not logged");
            Require((bool)typeof(MainForm).GetMethod("DrawingOwnerEnabled",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[main.Handle])!,"Native owner disabled");
            log.Close();Require(log.LastMessage is null,"Messages not cleared");var next=main.ShowNotification("Fresh","third");Require(next.Details.Text=="third","Old history restored");next.Close();main.Close();
        });
        Check("Minimized recording toolbar refresh preserves expanded window bounds on restore",()=>{
            foreach(bool tray in new[]{false,true})
            foreach(bool custom in new[]{false,true})
            {
                var settings=Config("restore");settings.MinimizeToTray=tray;
                using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();
                var recording=new Session();main.RecordingSessionFactory=_=>recording;
                if(custom)main.Size=new Size(main.Width+77,main.Height-63);
                Call(main,"ToggleRecording");Application.DoEvents();Require(recording.Active,"Recording did not start");
                var before=main.Bounds;main.WindowState=FormWindowState.Minimized;Application.DoEvents();
                for(int i=0;i<3;i++)Call(main,"UpdateRecordingVisual");
                if(tray)Call(main,"RestoreMainFromTray");else main.WindowState=FormWindowState.Normal;
                Application.DoEvents();Call(main,"UpdateRecordingVisual");
                Require(main.Bounds==before,$"Restore changed bounds from {before} to {main.Bounds}, custom={custom}, tray={tray}, "+
                    $"state={main.WindowState}, visible={main.Visible}, restore={main.RestoreBounds}, focused={main.ContainsFocus}, "+
                    $"foreground={WindowCapture.GetForegroundWindow()==main.Handle}, modifiers={Control.ModifierKeys}");
                Call(main,"ToggleRecording");main.Close();
            }
        });
        Check("Log Home and End navigate with either the log or the Close button focused",()=>{
            using var main=new MainForm(Config("history"),preview:true);main.Show();
            var log=main.ShowHistoryLog();log.Append("History",string.Join(Environment.NewLine,Enumerable.Range(1,120)));
            log.Activate();
            foreach(Control control in new Control[]{log.Log,log.Controls.OfType<Button>().Single()})
            {
                control.Focus();Application.DoEvents();
                foreach(var key in new[]{Keys.Home,Keys.End})
                {
                    log.Log.Select(1,0);
                    CheckLogKey(control,key);
                    Require(log.Log.SelectionStart==(key==Keys.Home?0:log.Log.TextLength),$"Wrong log position: {key}, actual={log.Log.SelectionStart}, length={log.Log.TextLength}");
                }
            }
            log.Close();main.Close();
        });
        Check("Failed recording notice places the recovery command one blank line below the source list",()=>{
            using var main=new MainForm(Config("recovery-note"),preview:true);main.Show();Set(main,"preview",false);
            string message="Test failure\nrec.video.source.mkv\nrec.source.audio.mka\n";
            foreach(string lang in new[]{"en-US","ko-KR"})
            {
                L.Load(lang);main.RecordingCompleted(false,message);
                var notice=Field<NotificationForm>(main,"recordingWarningWindow");
                string hint=L.T("recovery.failureHint");
                Require(hint!="recovery.failureHint" && notice.Details.Text.ReplaceLineEndings("\n")==message.TrimEnd()+
                    "\n\n"+hint,"Source paths, blank line or hint missing: "+lang);
                notice.Close();
            }
            Set(main,"preview",true);main.Close();
        });
        Check("Recording start/stop, area dragging and arrow movement work while log stays open",()=>{
            using var main=new MainForm(Config("controls"),preview:true);main.Show();Application.DoEvents();var log=main.ShowNotification("Error","keep open");var fake=new Session();main.RecordingSessionFactory=_=>fake;
            Call(main,"ToggleRecording");Require(fake.Active&&main.Enabled&&log.Visible,"Log blocked recording start");Call(main,"ToggleRecording");Require(!fake.Active&&log.Visible,"Stop closed the log or was blocked");
            var area=Field<AreaForm>(main,"area");area.FixedArea=false;area.Locked=false;area.Show();area.Activate();Application.DoEvents();var before=area.CaptureArea;
            typeof(Control).GetMethod("OnKeyDown",Flags)!.Invoke(area,[new KeyEventArgs(Keys.Right)]);typeof(Control).GetMethod("OnKeyUp",Flags)!.Invoke(area,[new KeyEventArgs(Keys.Right)]);Require(area.CaptureArea.X==before.X+1,"Arrow movement blocked");
            var dragBefore=area.CaptureArea;typeof(Control).GetMethod("OnMouseDown",Flags)!.Invoke(area,[new MouseEventArgs(MouseButtons.Left,1,20,area.Height-10,0)]);Require(Field<bool>(area,"dragging"),"Drag initiation blocked");Set(area,"dragStart",Cursor.Position-new Size(7,3));typeof(Control).GetMethod("OnMouseMove",Flags)!.Invoke(area,[new MouseEventArgs(MouseButtons.Left,1,27,area.Height-7,0)]);Require(area.CaptureArea.Location==dragBefore.Location+new Size(7,3),"Drag movement blocked");typeof(Control).GetMethod("OnMouseUp",Flags)!.Invoke(area,[new MouseEventArgs(MouseButtons.Left,1,20,area.Height-10,0)]);Require(log.Visible,"Movement closed log");area.Hide();main.Close();
        });
        Check("DX Ctrl+Alt+D follows configured game even when foreground is invalid; observer pipeline dispatches",()=>{
            var s=Config("dx");var shots=new ScreenshotTestFiles(s,root);s.DirectXScreenshotKey="Ctrl+Alt+D";using var main=new MainForm(s,preview:true);main.Show();Application.DoEvents();s.CaptureTarget="GameWindow";s.GameWindowAutoDetect=false;s.CaptureWindowHandle=0x123456;s.CaptureWindowProcessId=555;
            main.ForegroundWindowSource=()=>new IntPtr(0x654321);int captures=0;long selected=0;
            main.DirectXFrameSource=(draft,reserve,token)=>{captures++;selected=draft.CaptureWindowHandle;Require(reserve(160*120*4),"Queue full");return new(new(0,0,160,120),new byte[160*120*4],false);};
            var observer=main.UseSimulatedKeyObserver();
            var key=Native.ParseKey(s.DirectXScreenshotKey);
            observer.Configure([new(key.Mod,key.Key,30)],Field<int>(main,"keyEpoch"));
            void Press(int attempt,bool repeat=false)
            {
                var previous=main.ScreenshotTask;
                Require(observer.Process(key.Key,true,3),$"DX press {attempt} not matched");
                try
                {
                    // Pump the same posted message used by the desktop observer.
                    Application.DoEvents();
                    var task=main.ScreenshotTask;
                    Require(task!=null&&task!=previous,$"DX press {attempt} did not start a new task");
                    Wait(task!);
                    if(repeat)
                    {
                        Require(observer.Process(key.Key,true,3),"DX repeat not consumed");
                        Application.DoEvents();
                        Require(main.ScreenshotTask==task,"DX repeat started another task");
                    }
                }
                finally{Require(observer.Process(key.Key,false,3),$"DX release {attempt} not consumed");}
            }
            Press(1,repeat:true);
            shots.RequireNext(s.ScreenshotFormat);
            Require(captures==1,$"DX calls after first press and repeat: {captures}");
            Require(selected==s.CaptureWindowHandle,"Wrong foreground target");
            var log=main.ShowNotification("Error","still usable");
            Require(log.Visible,"DX notification did not open");
            Press(2);
            shots.RequireNext(s.ScreenshotFormat);
            Require(captures==2,$"DX calls after second press: {captures}");
            Require(selected==s.CaptureWindowHandle,"DX target changed with notification open");
            Require(log.Visible,$"DX notification closed: disposed={log.IsDisposed}, mainVisible={main.Visible}, state={main.WindowState}, foreground={WindowCapture.GetForegroundWindow()==main.Handle}");
            main.DirectXFrameSource=(_,_,_)=>throw new IOException("DX failure fixture");
            Press(3);
            shots.RequireUnchanged();
            // Preview suppresses automatic windows; explicitly exercise the same append path.
            Call(main,"ShowHotkeyNotice","Error","DX failure fixture");Require(log.Details.Text=="DX failure fixture"&&Field<MemoryMessageLog>(main,"messageHistory").Text.Contains("still usable"),"Notification/history separation failed");main.Close();
        });
        Check("DX recording status appends live window title only while recording",()=>{
            var s=Config("caption");using var main=new MainForm(s,preview:true);using var target=new Form{Text="Game A"};_=target.Handle;s.CaptureTarget="GameWindow";s.CaptureWindowHandle=target.Handle.ToInt64();s.CaptureWindowProcessId=Environment.ProcessId;s.CaptureWindowTitle="stored";Call(main,"RememberRecordingTarget");var fake=new Session();fake.Start();Set(main,"session",fake);
            main.SetStatus("Recording",showDialog:false);var label=Field<Label>(main,"status");Require(label.Text=="Recording / Game A","No game suffix");target.Text="Game B";main.SetStatus("Paused",showDialog:false);Require(label.Text=="Paused / Game B","Stale title");fake.Stop();main.SetStatus("Saved",showDialog:false);Require(label.Text=="Saved","Title persisted after stop");
        });
    }
    sealed class Session:IRecordingSession
    {
        public bool Active{get;private set;}public bool Paused=>false;public bool Finalizing=>false;public int Frames=>1;public TimeSpan Elapsed=>TimeSpan.FromSeconds(1);
        public event Action<string>? Message{add{}remove{}}public event Action<bool,string>? Completed;
        public void Start()=>Active=true;public void Stop(){Active=false;Completed?.Invoke(true,"");}public void TogglePause(){}public void MoveArea(Rectangle bounds){}public void Dispose()=>Active=false;
    }
}


