using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal sealed class LiveCursorTests:Form
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
    static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,Flags)!.GetValue(o)!;
    static void Call(object o,string n)=>o.GetType().GetMethod(n,Flags)!.Invoke(o,null);
    readonly System.Windows.Forms.Timer animation=new(){Interval=40};int tick;
    internal LiveCursorTests(string directory,bool testDesktop=true)
    {
        Directory.CreateDirectory(directory);ClientSize=new Size(320,240);StartPosition=FormStartPosition.Manual;Location=Screen.PrimaryScreen!.WorkingArea.Location+new Size(80,100);TopMost=true;Text="Live cursor verification";
        animation.Tick+=(s,e)=>{tick++;Invalidate();};
        Shown+=async(s,e)=>
        {
            var results=new List<object>();
            async Task Check(string name,Func<Task> test){try{await test();results.Add(new{name,passed=true});}catch(Exception error){results.Add(new{name,passed=false,error=error.ToString()});}File.WriteAllText(Path.Combine(directory,"live-cursor-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
            await Check("UI live cursor / local F9 / global id16 / pause / rollback / saving and audio-only guards / pending UI",()=>
            {
                using var main=new MainForm(new Settings(Path.Combine(directory,"ui.ini")),preview:true);main.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(main,"inputs");
                var button=Field<Button>(main,"targetShortcutButton");var clear=inputs["HideKey"].Parent!.Controls.OfType<Button>().First();var file=inputs["ScreenshotSoundFile"];
                int above=button.PointToScreen(Point.Empty).Y-clear.PointToScreen(Point.Empty).Y-clear.Height,below=file.PointToScreen(Point.Empty).Y-button.PointToScreen(Point.Empty).Y-button.Height;
                if(above!=6||below!=18)throw new Exception($"Button-only shift: {above}/{below}");
                foreach(string key in new[]{"SystemAudio","Microphone","Webcam","Cursor"})if(!((SourceToggle)inputs[key]).HintText.Contains(L.T("toggle.globalShortcutHint")))throw new Exception("Missing tooltip "+key);
                main.SelectAudioOnly("AAC");var notice=Field<Label>(main,"audioModeNotice");if(notice.Text!="<소리만 녹음 상태입니다>"||notice.Font.Size!=16||!notice.Font.Bold||notice.Parent!=inputs["Hardware"].Parent)throw new Exception("Audio-only mode label");
                main.InvokeTargetAction(1);if(notice.Text!="")throw new Exception("Mode notice not cleared");
                var fake=new CursorSession();typeof(MainForm).GetField("session",Flags)!.SetValue(main,fake);Call(main,"UpdateRecordingVisual");var cursor=(CheckBox)inputs["Cursor"];bool before=cursor.Checked;
                if(!cursor.Enabled)throw new Exception("Live cursor disabled");main.HandleFunctionKey(Keys.F9);if(cursor.Checked==before||fake.Cursor!=cursor.Checked)throw new Exception("F9 did not update session");
                var msg=Message.Create(main.Handle,0x312,(IntPtr)16,IntPtr.Zero);typeof(MainForm).GetMethod("WndProc",Flags)!.Invoke(main,new object[]{msg});if(cursor.Checked!=before||fake.Cursor!=before)throw new Exception("Global cursor did not toggle");
                fake.Paused=true;main.HandleFunctionKey(Keys.F9);if(fake.Cursor==before)throw new Exception("Paused toggle");before=cursor.Checked;fake.Fail=true;cursor.Checked=!before;if(cursor.Checked!=before)throw new Exception("Failed toggle was not rolled back");
                fake.Active=false;fake.Finalizing=true;Call(main,"UpdateRecordingVisual");if(cursor.Enabled)throw new Exception("Saving cursor enabled");
                typeof(MainForm).GetField("session",Flags)!.SetValue(main,null);Call(main,"UpdateRecordingVisual");main.SelectAudioOnly("AAC");if(cursor.Enabled)throw new Exception("Audio-only cursor enabled");main.Close();return Task.CompletedTask;
            });
            await Check("General notification closes with Space while text has focus",()=>
            {
                bool closed=false;using var timer=new System.Windows.Forms.Timer{Interval=30};timer.Tick+=(s,e)=>{var dialog=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Text=="Space notice verification");if(dialog is null||closed)return;closed=true;var text=dialog.Controls.OfType<TextBox>().Single();text.Focus();PostMessage(text.Handle,0x100,(IntPtr)Keys.Space,IntPtr.Zero);};timer.Start();HelpService.ShowText(this,"Space notice verification","Audio is disabled");timer.Stop();if(!closed)throw new Exception("No notification");return Task.CompletedTask;
            });
            foreach(bool fixedRate in new[]{true,false})await Check("Synthetic cursor / lossless output / "+(fixedRate?"CFR":"VFR")+" / OFF-ON-pause-OFF-resume",async()=>
            {
                string folder=Path.Combine(directory,fixedRate?"synthetic-cfr":"synthetic-vfr");Directory.CreateDirectory(folder);
                var settings=new Settings(Path.Combine(folder,"profile.ini")){OutputFolder=folder,Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location+new Size(60,80),new Size(160,120)),EncodingMode="Direct",DirectEncoder="CPU",Codec="FFV1",Container="mkv",Mode="화면만",Cursor=false,FixedFps=fixedRate,Fps=30,KeyframeInterval=0};
                using var source=new CursorFrames();using var session=new DirectRecordingSession(settings,()=>source,(s,p)=>new AudioCaptureSession(s,p,Array.Empty<WaveFormat>()));var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,path)=>done.TrySetResult((ok,path));
                session.Start();await Task.Delay(350);double offTime=session.Elapsed.TotalSeconds/2;session.SetCursorCapture(true);double onStart=session.Elapsed.TotalSeconds;await Task.Delay(400);session.TogglePause();var paused=session.Elapsed;session.SetCursorCapture(false);await Task.Delay(180);if(session.Elapsed!=paused)throw new Exception("Pause clock changed");session.TogglePause();double resumed=session.Elapsed.TotalSeconds;await Task.Delay(400);session.Stop();var outcome=await done.Task.WaitAsync(TimeSpan.FromSeconds(30));if(!outcome.Item1)throw new Exception(outcome.Item2);
                string output=Directory.GetFiles(folder,"*.mkv").Single();int index=0;
                foreach(var sample in new[]{(offTime,false),(onStart+.18,true),(resumed+.18,false)})
                {
                    string pixel=Path.Combine(folder,"pixel"+(index++)+".rgb");var decoded=await RecordingSession.RunFfmpeg(new[]{"-v","error","-nostdin","-i",output,"-vf","fps=30,crop=1:1:80:60","-ss",sample.Item1.ToString("F4",System.Globalization.CultureInfo.InvariantCulture),"-frames:v","1","-pix_fmt","rgb24","-f","rawvideo",pixel},15);if(decoded.Code!=0)throw new Exception(decoded.Log);var bytes=File.ReadAllBytes(pixel);var expected=sample.Item2?new byte[]{255,255,255}:new byte[]{140,100,60};if(!bytes.SequenceEqual(expected))throw new Exception("Cursor image not updated at "+sample.Item1+": "+Convert.ToHexString(bytes));
                }
            });
            animation.Start();
            if(testDesktop)foreach(bool direct in new[]{true,false})foreach(string api in new[]{"DesktopDuplication","WindowsGraphicsCapture"})
            await Check((direct?"Direct":"Windows automatic")+" / "+api+" / OFF-ON-pause-OFF-resume-ON",async()=>
            {
                string folder=Path.Combine(directory,(direct?"direct-":"windows-")+api);Directory.CreateDirectory(folder);
                var settings=new Settings(Path.Combine(folder,"test.ini")){OutputFolder=folder,Area=new Rectangle(PointToScreen(Point.Empty),ClientSize),CaptureTarget="Rectangle",EncodingMode=direct?"Direct":"Automatic",DirectEncoder="CPU",Codec="H264",Mode="화면만",CaptureApi=api,Cursor=false,SystemAudio=false,Microphone=false,Fps=30,FixedFps=true,Container="mp4",Hardware=false};
                AudioCaptureSession Audio(Settings s,string p)=>new(s,p,Array.Empty<WaveFormat>());
                using IRecordingSession session=direct?new DirectRecordingSession(settings,()=>new DirectRecordingSession.NativeSource(settings),Audio):new RecordingSession(settings,Audio);
                var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,path)=>done.TrySetResult((ok,path));
                try
                {
                    session.Start();await Task.Delay(500);var live=(ICursorCaptureControl)session;if(!live.CanSetCursorCapture)throw new Exception("Live capability unavailable");live.SetCursorCapture(true);await Task.Delay(450);session.TogglePause();live.SetCursorCapture(false);await Task.Delay(150);session.TogglePause();await Task.Delay(400);live.SetCursorCapture(true);await Task.Delay(400);session.Stop();var outcome=await done.Task.WaitAsync(TimeSpan.FromSeconds(30));if(!outcome.Item1)throw new Exception(outcome.Item2);
                    if(live.CanSetCursorCapture)throw new Exception("Capability remains after stop");
                    var output=Directory.GetFiles(folder,"*.mp4").Single();var decoded=await RecordingSession.RunFfmpeg(new[]{"-v","error","-nostdin","-i",output,"-an","-f","null","-"},15);if(decoded.Code!=0||new FileInfo(output).Length<500)throw new Exception("Output cannot decode: "+decoded.Log);
                }
                finally{if(session.Active){session.Stop();await done.Task.WaitAsync(TimeSpan.FromSeconds(30));}}
            });
            animation.Stop();Close();
        };
    }
    protected override void OnPaint(PaintEventArgs e){e.Graphics.Clear(Color.FromArgb(60,130,190));e.Graphics.FillRectangle(Brushes.Gold,(tick*5)%260,60,40,70);}
    sealed class CursorFrames:DirectRecordingSession.IFrameSource,DirectRecordingSession.ICursorFrameSource
    {
        bool cursor;readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();double last=-1;
        public void SetCursorCapture(bool enabled)=>Volatile.Write(ref cursor,enabled);
        public int Read(byte[] pixels)
        {
            double now=clock.Elapsed.TotalSeconds;if(now-last<1.0/30)return 0;last=now;bool show=Volatile.Read(ref cursor);
            for(int y=0;y<120;y++)for(int x=0;x<160;x++){int at=(y*160+x)*4;bool point=show&&x>=72&&x<88&&y>=52&&y<68;pixels[at]=point?(byte)255:(byte)60;pixels[at+1]=point?(byte)255:(byte)100;pixels[at+2]=point?(byte)255:(byte)140;pixels[at+3]=255;}return 1;
        }
        public void MoveTo(Point location){}public void Dispose(){}
    }
    sealed class CursorSession:IRecordingSession,ICursorCaptureControl
    {
        public bool Active{get;set;}=true;public bool Paused{get;set;}public bool Finalizing{get;set;}public int Frames=>1;public TimeSpan Elapsed=>TimeSpan.FromSeconds(1);public bool Cursor,Fail;
        public bool CanSetCursorCapture=>Active&&!Finalizing;
        public void SetCursorCapture(bool enabled){if(Fail){Fail=false;throw new IOException("test");}Cursor=enabled;}
        public event Action<string>? Message{add{}remove{}}public event Action<bool,string>? Completed{add{}remove{}}
        public void Start(){}public void Stop(){Active=false;}public void TogglePause(){}public void MoveArea(Rectangle area){}public void Dispose(){}
    }
}
