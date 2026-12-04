using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class StorageUiTests
{
    const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,Flags)!.GetValue(o)!;
    static void Call(object o,string name)=>o.GetType().GetMethod(name,Flags)!.Invoke(o,null);
    sealed class Session : IRecordingSession
    {
        public bool Active{get;set;}=true;public bool Paused{get;set;}public bool Finalizing=>false;public int Frames=>0;public TimeSpan Elapsed=>TimeSpan.FromSeconds(3661);public int Stops;
        public event Action<string>? Message{add{} remove{}}public event Action<bool,string>? Completed{add{} remove{}}
        public void Start(){}public void Stop(){Stops++;Active=false;}public void TogglePause(){}public void MoveArea(Rectangle area){}public void Dispose(){}
    }
    sealed class Frames : DirectRecordingSession.IFrameSource
    {
        int phase;
        public int Read(byte[] pixels){Array.Fill(pixels,(byte)(++phase%200));return 1;}
        public void MoveTo(Point point){}public void Dispose(){}
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",OutputFolder=directory};
        void Check(string name,Action test){try{L.Load("ko-KR");test();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}}
        Check("500 MB default / INI roundtrip / validation / inclusive exact byte threshold / real filesystem query",()=>
        {
            var s=Config("defaults");if(s.StopFreeSpaceMB!=500)throw new Exception("Default");s.StopFreeSpaceMB=750;s.Save();if(new Settings(s.ConfigPath).StopFreeSpaceMB!=750)throw new Exception("Roundtrip");
            File.WriteAllText(s.ConfigPath,"[Recorder]\nStopFreeSpaceMB=-1\n");if(new Settings(s.ConfigPath).StopFreeSpaceMB!=1)throw new Exception("Minimum");
            if(!StorageSpace.AtLimit(500*StorageSpace.MB,500)||StorageSpace.AtLimit(500*StorageSpace.MB+1,500)||!StorageSpace.AtLimit(0,500))throw new Exception("Boundary");
            if(StorageSpace.AvailableBytes(Path.Combine(directory,"not-yet-created","nested"))<=0)throw new Exception("Real query");
        });
        Check("Start blocked at threshold before recording files; above threshold allowed",()=>
        {
            using var f=new MainForm(Config("preflight"),preview:true);f.ReadAvailableSpace=_=>500*StorageSpace.MB;
            try{Call(f,"EnsureStorageBeforeRecording");throw new Exception("Start not blocked");}catch(TargetInvocationException e) when(e.InnerException is IOException){}
            f.ReadAvailableSpace=_=>500*StorageSpace.MB+1;Call(f,"EnsureStorageBeforeRecording");
        });
        foreach(var mode in new[]{"video","audio","paused","check-error"})Check("Automatic stop / one stop only / reason retained: "+mode,()=>
        {
            var s=Config("stop-"+mode);if(mode=="audio")s.CaptureTarget="Audio";
            using var f=new MainForm(s,preview:true);f.Show();Application.DoEvents();
            var session=new Session{Paused=mode=="paused"};typeof(MainForm).GetField("session",Flags)!.SetValue(f,session);
            f.ReadAvailableSpace=_=>501*StorageSpace.MB;f.CheckStorageSpace();if(session.Stops!=0)throw new Exception("Early stop");
            f.ReadAvailableSpace=mode=="check-error"?(_=>throw new IOException("test read failure")):(_=>500*StorageSpace.MB);
            f.CheckStorageSpace();f.CheckStorageSpace();if(session.Stops!=1||Field<string>(f,"storageStopNotice").Length==0)throw new Exception("Stop/reason");f.Close();
        });
        Check("Low-space monitor stops real CPU encoder and completes final output without deleting a completed recording",()=>
        {
            var s=Config("real-encoder");s.EncodingMode="Direct";s.DirectEncoder="CPU";s.Codec="H264";s.Mode="화면만";s.SystemAudio=false;s.Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location,new Size(64,48));s.Fps=30;
            using var f=new MainForm(s,preview:true);f.Show();Application.DoEvents();
            using var recording=new DirectRecordingSession(s,()=>new Frames());
            var completion=new TaskCompletionSource<(bool ok,string message)>(TaskCreationOptions.RunContinuationsAsynchronously);
            recording.Completed+=(ok,message)=>completion.TrySetResult((ok,message));recording.Start();
            typeof(MainForm).GetField("session",Flags)!.SetValue(f,recording);
            Thread.Sleep(300);f.ReadAvailableSpace=_=>500*StorageSpace.MB;f.CheckStorageSpace();
            var deadline=DateTime.UtcNow.AddSeconds(30);while(!completion.Task.IsCompleted&&DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(10);}
            if(!completion.Task.IsCompleted)throw new Exception("Normal stop did not complete");
            var result=completion.Task.Result;if(!result.ok||!File.Exists(result.message)||new FileInfo(result.message).Length==0)throw new Exception(result.message);
            f.Close();
        });
        foreach(var code in new[]{"ko-KR","en-US"})Check("Localized format help, disabled MP4, folder row, compact width / hints / initial compact: "+code,()=>
        {
            var s=Config("ui-"+code);s.Language=code;
            using var f=new MainForm(s,preview:true);f.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(f,"inputs");var panel=Field<FlowLayoutPanel>(f,"panel");
            var folder=Field<Button>(f,"folderButton");if(folder.Parent!=inputs["OutputFolder"].Parent||folder.Left<=inputs["OutputFolder"].Right||!folder.Parent!.ClientRectangle.Contains(folder.Bounds))throw new Exception("Folder row");
            var codec=(ComboBox)inputs["Codec"];var container=(ComboBox)inputs["Container"];var mp4=container.Parent!.Controls.OfType<RadioButton>().Single(x=>x.Tag?.ToString()=="mp4");
            codec.SelectedItem="FFV1";if(mp4.Enabled||container.Text!="mkv"||container.Parent.Controls.OfType<RadioButton>().Where(x=>x!=mp4).Any(x=>!x.Enabled))throw new Exception("Lossless choices");
            codec.SelectedItem="H264";if(!mp4.Enabled||!mp4.Checked)throw new Exception("MP4 restored");
            if(!container.Parent.Controls.OfType<Button>().Any())throw new Exception("Format help missing");
            var tip=Field<ToolTip>(f,"recordHint");var arrow=Field<Button>(f,"compactButton");if(tip.GetToolTip(arrow)!=L.T("compact.collapseHint")+"\n"+L.T("compact.shortcutHint",L.T("hotkeys.none")))throw new Exception("Collapse hint");
            using(var img=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(img,new Rectangle(Point.Empty,f.Size));img.Save(Path.Combine(directory,code+"-expanded.png"));}
            Call(f,"ToggleCompact");Application.DoEvents();if(tip.GetToolTip(arrow)!=L.T("compact.expandHint")+"\n"+L.T("compact.shortcutHint",L.T("hotkeys.none")))throw new Exception("Expand hint");
            var last=Field<Dictionary<string,Control>>(f,"inputs")["Cursor"];var edge=f.RectangleToClient(last.RectangleToScreen(last.ClientRectangle)).Right;
            if(f.ClientSize.Width-edge>40||!f.ClientRectangle.Contains(f.RectangleToClient(arrow.RectangleToScreen(arrow.ClientRectangle))))throw new Exception("Compact blank space/clipping");
            int idle=f.Width;var session=new Session();typeof(MainForm).GetField("session",Flags)!.SetValue(f,session);Call(f,"UpdateRecordingVisual");Application.DoEvents();
            if(f.Width!=idle||!Field<Label>(f,"recordingTime").Visible)throw new Exception("Recording compact clock space");
            using(var img=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(img,new Rectangle(Point.Empty,f.Size));img.Save(Path.Combine(directory,code+"-compact-recording.png"));}
            session.Active=false;Call(f,"UpdateRecordingVisual");if(f.Width!=idle||!Field<Button>(f,"advancedSettings").Visible)throw new Exception("Idle compact restore");f.Close();
            using var restored=new MainForm(new Settings(s.ConfigPath),preview:true);restored.Show();Application.DoEvents();if(restored.Width!=idle)throw new Exception("Startup compact width");restored.Close();
            using var advanced=new EncoderSettingsForm(s);advanced.Show();advanced.StopFreeSpaceMB.Value=650;advanced.SaveValues();if(s.StopFreeSpaceMB!=650||new Settings(s.ConfigPath).StopFreeSpaceMB!=650)throw new Exception("Advanced persistence");
        });
        File.WriteAllText(Path.Combine(directory,"storage-ui-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
}
