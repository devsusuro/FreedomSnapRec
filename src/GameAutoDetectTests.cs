using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class GameAutoDetectTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int command);
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,Flags)!.GetValue(o)!;
    static void Require(bool ok,string why){if(!ok)throw new Exception(why);}
    static void Pump(){Application.DoEvents();Thread.Sleep(10);}
    static T Wait<T>(Task<T> task){long end=Environment.TickCount64+60000;while(!task.IsCompleted&&Environment.TickCount64<end)Pump();Require(task.IsCompleted,"Async timeout");return task.GetAwaiter().GetResult();}
    internal static void Run(string root,bool native=true)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});Environment.ExitCode=1;}File.WriteAllText(Path.Combine(root,"results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config()=>new(Path.Combine(root,Guid.NewGuid()+".ini")){ToolsFolder=Path.GetFullPath("outputs/FreedomSnapRec/tools"),OutputFolder=root,Codec="HEVC",DirectEncoder="NVIDIA",EncodingMode="Direct",H265Hdr=true,Container="mkv",SystemAudio=false,Microphone=false,Webcam=false,Cursor=false,Area=new(50,50,600,448)};
        Check("Game menu shares pending work, retries failures, preserves order and caches successful empty results",()=>
        {
            using var subject=new MainForm(Config(),preview:true);
            using var gate=new ManualResetEventSlim();
            var samples=Enumerable.Range(1,3).Select(id=>new CaptureWindow(0,"Game "+id,"Demo",id,new(0,0,320,180))).ToList();
            int calls=0;
            subject.GameMenuWindowSource=()=>
            {
                int attempt=Interlocked.Increment(ref calls);
                if(!gate.Wait(3000))throw new TimeoutException();
                if(attempt==1)throw new IOException("test enumeration failure");
                return attempt==4 ? [] : samples;
            };
            void Finish(Task task)
            {
                long until=Environment.TickCount64+4000;
                while(!task.IsCompleted&&Environment.TickCount64<until)Pump();
                Require(task.IsCompletedSuccessfully,"Game search did not finish");
            }
            var pending=subject.RefreshGameMenuCandidates();
            bool shared=ReferenceEquals(pending,subject.RefreshGameMenuCandidates());
            gate.Set();Finish(pending);
            Require(shared&&calls==1&&Field<bool>(subject,"gameMenuIncomplete"),"Failed query was cached or duplicated");
            subject.GameMenuCandidateSource=_=>throw new UnauthorizedAccessException("test");
            Finish(subject.RefreshGameMenuCandidates());
            Require(calls==2&&Field<bool>(subject,"gameMenuIncomplete")&&!Field<bool>(subject,"gameMenuCandidatesReady"),"All failed candidates counted as empty");
            subject.GameMenuCandidateSource=window=>window.ProcessId==2?throw new TimeoutException():true;
            Finish(subject.RefreshGameMenuCandidates());
            Require(calls==3&&Field<CaptureWindow[]>(subject,"gameMenuCandidates").SequenceEqual(new[]{samples[0],samples[2]}),"Partial query lost valid candidates");
            Finish(subject.RefreshGameMenuCandidates());Finish(subject.RefreshGameMenuCandidates());
            Require(calls==4&&Field<bool>(subject,"gameMenuCandidatesReady")&&!Field<bool>(subject,"gameMenuIncomplete")&&Field<CaptureWindow[]>(subject,"gameMenuCandidates").Length==0,"Empty result not cached");
        });
        Check("Automatic detection excludes shell, editors, browsers and chat apps",()=>{
            foreach(string name in new[]{"explorer","ChatGPT","NOTEPAD++","steamwebhelper","msedge","pwsh"})Require(!MainForm.AutomaticGameProcessAllowed(name),"Unexpected automatic probe: "+name);
            Require(MainForm.AutomaticGameProcessAllowed("Trials of Mana-Win64-Shipping")&&MainForm.AutomaticGameProcessAllowed("GameHdrDx11Sample.x64"),"Game excluded");
        });
        Check("Automatic mode persists in INI and recording presets",()=>{
            var s=Config();s.CaptureTarget="GameWindow";s.GameWindowAutoDetect=true;s.Save();var loaded=new Settings(s.ConfigPath);Require(loaded.GameWindowAutoDetect,"INI flag lost");var preset=RecordingPreset.Capture("auto",s);var draft=preset.Draft(Config());Require(draft.GameWindowAutoDetect&&draft.CaptureWindowHandle==0,"Preset flag/handle");
        });
        using var form=new MainForm(Config(),preview:true);var originalProbe=form.AutoGameProbeSource;form.Show();ShowWindow(form.Handle,5);Pump();var settings=Field<Settings>(form,"settings");
        Check("Hover keeps target; parent click selects auto; submenu starts with auto",()=>{
            form.BuildTargetMenu();var menu=Field<ContextMenuStrip>(form,"targetMenu");var game=(TargetMenuItem)menu.Items.Cast<ToolStripItem>().Single(i=>i.Tag?.ToString()=="GameWindow");
            game.ShowDropDown();game.HideDropDown();Require(settings.CaptureTarget=="Rectangle","Hover changed mode");
            typeof(TargetMenuItem).GetMethod("OnMouseDown",Flags)!.Invoke(game,[new MouseEventArgs(MouseButtons.Left,1,3,3,0)]);Require(settings.CaptureTarget=="GameWindow"&&settings.GameWindowAutoDetect,"Parent did not select auto");game.HideDropDown();
            game.ShowDropDown();game.HideDropDown();Require(game.DropDownItems[0].Text==L.T("capture.game.auto")&&((ToolStripMenuItem)game.DropDownItems[0]).Checked,"Auto child not first/checked");menu.Close();
            Require(!form.RestoreMissingTargetWindow()&&settings.CaptureTarget=="GameWindow","Waiting auto incorrectly restored rectangle");
        });
        Check("Save-settings help is at y=0",()=>{var row=Field<Panel>(form,"settingsRow");Require(row.Controls.OfType<Button>().Single(b=>b.Tag?.ToString()=="settings_saving").Top==0,"Help position");});
        Check("Game target hotkey selects automatic mode without opening menus or activating main",()=>{
            var menu=Field<ContextMenuStrip>(form,"targetMenu");menu.Close();var active=Form.ActiveForm;bool visible=form.Visible;
            var method=typeof(MainForm).GetMethod("InvokeTargetActionCore",Flags)!;Require((bool)method.Invoke(form,[17])!,"Game hotkey not handled");
            Require(settings.CaptureTarget=="GameWindow"&&settings.GameWindowAutoDetect&&!menu.Visible,"Game hotkey did not select auto directly");
            Require(form.Visible==visible&&Form.ActiveForm==active,"Game hotkey changed activation");
        });
        Check("Own windows are excluded without probing; manual selection disables auto",()=>{
            int probes=0;form.AutoGameProbeSource=_=>{probes++;return true;};form.ForegroundWindowSource=()=>form.Handle;form.SelectAutomaticGame();Require(!Wait(form.ObserveAutoGameWindow(true))&&probes==0,"Own window probed");
            var own=new CaptureWindow(form.Handle,form.Text,"test",Environment.ProcessId,form.Bounds);form.SelectWindow(own);Require(settings.CaptureTarget=="Window"&&!settings.GameWindowAutoDetect,"Manual switch");
        });
        Check("Invalid remembered owner cannot start the previously confirmed window",()=>{
            form.SelectAutomaticGame();form.ForegroundWindowSource=()=>form.Handle;
            settings.CaptureWindowHandle=form.Handle.ToInt64();settings.CaptureWindowProcessId=Environment.ProcessId;
            var candidate=typeof(MainForm).GetField("autoGameCandidate",Flags)!;
            candidate.SetValue(form,new CaptureWindow(form.Handle,"stale","test",Environment.ProcessId+1,form.Bounds));
            Require(!Wait(form.ObserveAutoGameWindow(true)),"Invalid owner reused the previous target");
            Require(settings.CaptureWindowHandle==form.Handle.ToInt64(),"Previous target was discarded");
            form.SelectAutomaticGame();
            Require(candidate.GetValue(form)==null,"Reselect retained stale metadata");
        });
        Check("Screenshot deferral keeps the first game request and rejects reselection",()=>{
            form.SelectAutomaticGame();
            form.ForegroundWindowSource=()=>form.Handle;
            settings.CaptureWindowHandle=form.Handle.ToInt64();settings.CaptureWindowProcessId=Environment.ProcessId;
            var flag=typeof(MainForm).GetField("capturingScreenshot",Flags)!;
            int starts=0;
            form.RecordingSessionFactory=_=>{starts++;throw new InvalidOperationException("Unexpected session");};
            try
            {
                flag.SetValue(form,true);
                var toggle=typeof(MainForm).GetMethod("ToggleRecordingCore",Flags)!;
                toggle.Invoke(form,[false]);toggle.Invoke(form,[true]);
                var pending=Field<object>(form,"recordingStartAfterScreenshot");
                Require(pending.GetType().GetProperty("SkipDelay")!.GetValue(pending) is false,"Second request replaced the first");
                Require(pending.GetType().GetProperty("Game")!.GetValue(pending)!=null,"Missing game identity");
                form.SelectAutomaticGame();
                flag.SetValue(form,false);
                typeof(MainForm).GetMethod("StartAfterScreenshot",Flags)!.Invoke(form,null);
                Require(starts==0&&Field<object?>(form,"recordingStartAfterScreenshot")==null&&
                    Field<Label>(form,"status").Text==L.T("delay.cancelled"),"Stale start was not cancelled");
            }
            finally{flag.SetValue(form,false);form.RecordingSessionFactory=null;}
        });
        if(!native){form.Close();return;}
        form.AutoGameProbeSource=originalProbe;
        var nativeProbe=form.AutoGameProbeSource;
        foreach(var fixtureCase in new[]{("11","fp16"),("12","fp16"),("11","sdr"),("12","sdr")})
        {
            string api=fixtureCase.Item1,format=fixtureCase.Item2;settings.H265Hdr=format=="fp16";
            using var process=Process.Start(new ProcessStartInfo(Path.GetFullPath($"outputs/Codex_Docs/검증자료/DxHdrStages5_6/paced-samples/GameHdrDx{api}Sample.x64.exe"),format+" NVIDIA"){UseShellExecute=false})!;
            try
            {
                MemoryMappedFile? map=null;long deadline=Environment.TickCount64+8000;
                while(map is null&&Environment.TickCount64<deadline){try{map=MemoryMappedFile.OpenExisting($"Local\\SnapRec.HdrDx{api}.State.{process.Id}");}catch(FileNotFoundException){Pump();}}
                Require(map is not null,"Fixture state missing");using var state=map!;using var view=state.CreateViewAccessor(0,96,MemoryMappedFileAccess.ReadWrite);
                while(view.ReadInt32(16)==0&&Environment.TickCount64<deadline)Pump();Require(view.ReadInt32(16)==1,"Fixture init");var hwnd=new IntPtr(view.ReadInt64(8));
                while(!WindowCapture.TryClientBounds(hwnd,out _)&&Environment.TickCount64<deadline)Pump();Require(WindowCapture.TryClientBounds(hwnd,out _),"Fixture window not visible");form.ForegroundWindowSource=()=>hwnd;
                form.AutoGameProbeSource=d=>{try{bool ok=nativeProbe(d);File.WriteAllText(Path.Combine(root,"native-"+api+".json"),JsonSerializer.Serialize(new{ok,d.Codec,d.H265Hdr,d.DirectEncoder,d.EncodingMode}));return ok;}catch(Exception e){File.WriteAllText(Path.Combine(root,"probe-"+api+".txt"),e.ToString());throw;}};
                Check($"DX{api} {format} background frame verification and manual/auto switching",()=>{
                    form.SelectAutomaticGame();Require(Wait(form.ObserveAutoGameWindow(true)),"No confirmed DX target: "+form.AutoGameLastError);Require(settings.CaptureWindowHandle==hwnd.ToInt64(),"Wrong target");
                    form.ForegroundWindowSource=()=>form.Handle;Require(Wait(form.ObserveAutoGameWindow(true))&&settings.CaptureWindowHandle==hwnd.ToInt64(),"Own window lost target");
                    var recorded=settings.Snapshot();recorded.OutputFolder=Path.Combine(root,"recordings",api+"-"+format);Directory.CreateDirectory(recorded.OutputFolder);recorded.SystemAudio=recorded.Microphone=recorded.Webcam=recorded.Cursor=recorded.TextOverlayEnabled=false;recorded.FpsDisplayMode=0;recorded.Fps=10;recorded.FixedFps=true;recorded.HdrConversionGpu="";recorded.Mode="화면만";
                    using(var recording=new DirectRecordingSession(recorded,()=>DirectRecordingSession.CreateFrameSource(recorded),validateHdrMonitor:false))
                    {
                        var completed=new TaskCompletionSource<(bool,string)>();recording.Completed+=(ok,message)=>completed.TrySetResult((ok,message));recording.Start();long until=Environment.TickCount64+600;while(Environment.TickCount64<until)Pump();recording.Stop();var outcome=Wait(completed.Task);Require(outcome.Item1,"Recording failed: "+outcome.Item2);Require(recording.Frames>0,"No recorded frames");
                    }
                    form.BuildTargetMenu();var menu=Field<ContextMenuStrip>(form,"targetMenu");var game=(ToolStripMenuItem)menu.Items.Cast<ToolStripItem>().Single(i=>i.Tag?.ToString()=="GameWindow");game.ShowDropDown();game.HideDropDown();var child=game.DropDownItems.Cast<ToolStripItem>().Single(i=>i.Tag is CaptureWindow w&&w.Handle==hwnd);child.PerformClick();Require(!settings.GameWindowAutoDetect&&settings.CaptureWindowHandle==hwnd.ToInt64(),"Manual not fixed");
                    game.DropDownItems[0].PerformClick();Require(settings.GameWindowAutoDetect&&settings.CaptureWindowHandle==0,"Auto not restored");
                });
                Check($"DX{api} {format} stale asynchronous result cannot replace manual target",()=>{
                    form.ForegroundWindowSource=()=>hwnd;using var gate=new ManualResetEventSlim();form.AutoGameProbeSource=_=>{gate.Wait(4000);return true;};form.SelectAutomaticGame();var task=form.ObserveAutoGameWindow(true);form.SelectWindow(WindowCapture.Describe(hwnd)!);gate.Set();Wait(task);Require(settings.CaptureTarget=="Window"&&!settings.GameWindowAutoDetect,"Stale auto replaced manual");
                });
            }
            finally{if(!process.HasExited){process.CloseMainWindow();if(!process.WaitForExit(1500))process.Kill();}}
        }
        form.Close();
    }
}


