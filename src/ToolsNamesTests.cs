using System.Reflection;
using System.Diagnostics;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class ToolsNamesTests
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
    [return:System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    static extern bool CreateHardLink(string path,string existing,IntPtr reserved);
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    sealed class Frames:DirectRecordingSession.IFrameSource
    {public int Read(byte[] p){Array.Fill(p,(byte)90);return 1;}public void MoveTo(Point p){}public void Dispose(){}}
    internal static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Save()=>File.WriteAllText(Path.Combine(directory,"tools-names-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        void Check(string name,Action test){try{L.Load("ko-KR");test();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}Save();}
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        string Folder(string name){var p=Path.Combine(directory,name);Directory.CreateDirectory(p);return p;}
        Check("New and missing-key quality 70 / existing quality preserved / new flags roundtrip",()=>
        {
            var s=Config("defaults");if(s.Quality!=60||!s.SequenceOnCollisionOnly||s.ToolsFolder!=@".\tools\")throw new Exception("Defaults");
            File.WriteAllText(s.ConfigPath,"[Recorder]\nFps=30\n");if(new Settings(s.ConfigPath).Quality!=60)throw new Exception("Missing quality");
            s.Quality=80;s.SequenceOnCollisionOnly=false;s.ToolsFolder=Folder("external");s.Save();var loaded=new Settings(s.ConfigPath);
            if(loaded.Quality!=80||loaded.SequenceOnCollisionOnly||!Path.EndsInDirectorySeparator(loaded.ToolsFolder)||ToolPaths.Resolve(loaded.ToolsFolder,AppContext.BaseDirectory)!=Path.GetFullPath(s.ToolsFolder)+Path.DirectorySeparatorChar)throw new Exception("Roundtrip");
        });
        Check("Tool path relative child / external absolute / root / sibling / trailing separator",()=>
        {
            var root=Path.Combine(directory,"app");var child=Path.Combine(root,"nested","tools");
            if(ToolPaths.Store(child,root)!=@".\nested\tools\"||ToolPaths.Store(root,root)!=@".\")throw new Exception("Relative path");
            var sibling=Path.Combine(directory,"app-other");if(!Path.IsPathRooted(ToolPaths.Store(sibling,root))||!Path.EndsInDirectorySeparator(ToolPaths.Store(sibling,root)))throw new Exception("Sibling treated as child");
            try{ToolPaths.Store("",root);throw new Exception("Empty accepted");}catch(ArgumentException){}
        });
        Check("Collision-only unsuffixed / missing sequence reused / always numbered / no-date / empty prefix",()=>
        {
            var folder=Folder("collision");var time=OutputNameTests.Time;
            using(var n=OutputNames.Reserve(folder,"rec_","yyyyMMdd_HHmmss",3,".mp4",time,true)){if(!n.Path.EndsWith("rec_20261016_213045.mp4"))throw new Exception("First name");File.WriteAllText(n.Path,"keep");}
            File.WriteAllText(Path.Combine(folder,"rec_20261016_213045_002.mp4"),"keep2");
            using(var n=OutputNames.Reserve(folder,"rec_","yyyyMMdd_HHmmss",3,".mp4",time,true))if(!n.Path.EndsWith("_001.mp4"))throw new Exception("Missing sequence not reused");
            using(var n=OutputNames.Reserve(Folder("always"),"rec_","yyyyMMdd_HHmmss",3,".mp4",time,false))if(!n.Path.EndsWith("_001.mp4"))throw new Exception("Always numbered");
            using(var n=OutputNames.Reserve(Folder("no-date"),"shot","None",3,".png",time,true)){if(!n.Path.EndsWith("shot.png"))throw new Exception("No-date name");File.WriteAllText(n.Path,"keep");}
            using(var n=OutputNames.Reserve(Folder("no-date"),"shot","None",3,".png",time,true))if(!n.Path.EndsWith("shot_001.png"))throw new Exception("No-date suffix");
            using(var n=OutputNames.Reserve(Folder("empty"),"","None",3,".png",time,true))if(Path.GetFileName(n.Path)!="001.png")throw new Exception("Empty stem");
        });
        Check("Concurrent reservations remain unique including unsuffixed name and recoverable sources",()=>
        {
            var folder=Folder("parallel");File.WriteAllText(Path.Combine(folder,"rec_20261016_213045.source.audio.mka"),"keep");
            var jobs=Enumerable.Range(0,24).Select(_=>Task.Run(()=>{using var n=OutputNames.Reserve(folder,"rec_","yyyyMMdd_HHmmss",3,".mp4",OutputNameTests.Time,true);File.WriteAllText(n.Path,"new");return n.Path;})).ToArray();Task.WaitAll(jobs);
            if(jobs.Select(t=>t.Result).Distinct().Count()!=24||Directory.GetFiles(folder,"*.rrlock").Length!=0||File.ReadAllText(Path.Combine(folder,"rec_20261016_213045.source.audio.mka"))!="keep")throw new Exception("Collision or source overwritten");
        });
        Check("Tools tab / relative display / filename checkbox / preview / save and cancel",()=>
        {
            var s=Config("ui");using(var f=new EncoderSettingsForm(s))
            {
                f.Show();Application.DoEvents();if(f.Tabs.TabCount!=4||f.Tabs.TabPages[3].Text!="사용 도구"||f.ToolsFolder.Text!=@".\tools\"||!f.CollisionOnly.Checked)throw new Exception("Tools UI");
                if(f.RecordingNamePreview.Text.EndsWith("_001.mp4"))throw new Exception("Unsuffixed preview");f.CollisionOnly.Checked=false;if(!f.RecordingNamePreview.Text.EndsWith("_001.mp4"))throw new Exception("Numbered preview");
                f.Tabs.SelectedTab=(TabPage)f.Pages[3].Parent!;Application.DoEvents();using(var bmp=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bmp,new Rectangle(Point.Empty,f.Size));bmp.Save(Path.Combine(directory,"tools-tab.png"));}
                f.ToolsFolder.Text="";if(f.Save.Enabled)throw new Exception("Invalid path allowed");f.ToolsFolder.Text=Path.Combine(AppContext.BaseDirectory,"alt","tools");f.SaveValues();
            }
            var loaded=new Settings(s.ConfigPath);if(loaded.ToolsFolder!=@".\alt\tools\"||loaded.SequenceOnCollisionOnly)throw new Exception("Settings not saved");
            using(var f=new EncoderSettingsForm(s)){f.ToolsFolder.Text=Folder("not-saved");f.CollisionOnly.Checked=true;f.Close();}
            if(s.ToolsFolder!=@".\alt\tools\"||s.SequenceOnCollisionOnly)throw new Exception("Cancel changed settings");
        });
        Check("WGC decorated label keeps canonical API / warning text / bold help / duplicate-instance guidance",()=>
        {
            using var f=new MainForm(Config("main"),preview:true);f.Show();Application.DoEvents();
            var inputs=(Dictionary<string,Control>)typeof(MainForm).GetField("inputs",Flags)!.GetValue(f)!;var combo=(ComboBox)inputs["CaptureApi"];
            if(combo.SelectedItem?.ToString()!="WindowsGraphicsCapture"||!combo.Text.Contains("노란 외곽선 표시됨"))throw new Exception("Capture API label/value");
            typeof(MainForm).GetMethod("ReadSettings",Flags)!.Invoke(f,null);if(new Settings(Path.Combine(directory,"main.ini")).CaptureApi!="WindowsGraphicsCapture")throw new Exception("Decorated API saved");
            using var help=new HelpService();if(!help.Read("capture_method","").Contains("**테스트시 WindowsGraphicsCapture 의 결과가 프레임 누락이 살짝 더 적었습니다**")||!help.Read("video_codec","").Contains("호환성·속도"))throw new Exception("Help markup");
            string duplicate=L.T("ui.118");if(!duplicate.Contains("\n\n")||!duplicate.Contains("FreedomSnapRec.exe --config <ini파일명>")||!duplicate.EndsWith("폴더를 복사해도 여러 개 실행 가능합니다."))throw new Exception("Duplicate-instance message");f.Close();
        });
        Check("Simultaneous operations retain independent tool scopes; tool identity includes configured path",()=>
        {
            var a=Config("scope-a");var b=Config("scope-b");a.ToolsFolder=Folder("a");b.ToolsFolder=Folder("b");
            var tasks=new[]{a,b}.Select(s=>Task.Run(async()=>{using var scope=ToolPaths.Use(s);await Task.Delay(20);if(RecordingSession.Ffmpeg!=ToolPaths.For(s,"ffmpeg.exe")||ToolPaths.Ffprobe!=ToolPaths.For(s,"ffprobe.exe"))throw new Exception("Tool scope leaked");})).ToArray();Task.WaitAll(tasks);
            if(EncoderPreflight.Identity(a)==EncoderPreflight.Identity(b))throw new Exception("Tool cache identity reused");
        });
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            var s=Config("real-record");s.ToolsFolder=Folder("custom-tools");s.OutputFolder=Folder("recordings");s.Mode="화면만";s.SystemAudio=false;s.Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location,new Size(64,48));
            foreach(var name in new[]{"ffmpeg.exe","ffprobe.exe"})if(!CreateHardLink(Path.Combine(s.ToolsFolder,name),Path.Combine(AppContext.BaseDirectory,"tools",name),IntPtr.Zero))throw new IOException("Cannot link test tool");
            var defaults=new[]{"ffmpeg.exe","ffprobe.exe"}.Select(n=>Path.Combine(AppContext.BaseDirectory,"tools",n)).ToArray();
            foreach(var p in defaults)File.Move(p,p+".test-held");
            try
            {
                using var session=new DirectRecordingSession(s,()=>new Frames());var done=new TaskCompletionSource<(bool ok,string path)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,path)=>done.TrySetResult((ok,path));session.Start();
                var process=(Process)typeof(DirectRecordingSession).GetField("encoder",Flags)!.GetValue(session)!;
                if(!string.Equals(process.MainModule!.FileName,ToolPaths.For(s,"ffmpeg.exe"),StringComparison.OrdinalIgnoreCase))throw new Exception("Wrong encoding executable");
                await Task.Delay(300);session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(30));if(!result.ok||!File.Exists(result.path)||Path.GetFileNameWithoutExtension(result.path).EndsWith("_001"))throw new Exception(result.path);
                var stem=Path.Combine(s.OutputFolder,"crash");File.Copy(result.path,stem+".video.source.mkv");var candidate=RecordingRecovery.Scan(s.OutputFolder).Single();var recovered=await RecordingRecovery.Recover(candidate,null,CancellationToken.None,s);
                if(!File.Exists(recovered.Path))throw new Exception("Custom-tool recovery failed");
                results.Add(new{name="Actual CPU recording and recovery use custom FFmpeg/ffprobe with default tools unavailable",passed=true});
            }
            finally{foreach(var p in defaults)if(File.Exists(p+".test-held"))File.Move(p+".test-held",p);}
        }
        catch(Exception e){results.Add(new{name="Actual CPU recording and recovery use custom FFmpeg/ffprobe with default tools unavailable",passed=false,error=e.ToString()});}
        Save();
    }
}
