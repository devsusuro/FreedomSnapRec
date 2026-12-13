using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class CaptureNamingTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static object? Call(object o,string name,params object[] args)=>o.GetType().GetMethod(name,Flags)!.Invoke(o,args);
    static void Require(bool ok,string message){if(!ok)throw new Exception(message);}
    static void Wait(Task task){long until=Environment.TickCount64+20000;while(!task.IsCompleted&&Environment.TickCount64<until){Application.DoEvents();Thread.Sleep(10);}Require(task.IsCompleted,"Timeout");task.GetAwaiter().GetResult();}
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);var results=new List<object>();
        void Check(string name,Action body){try{SynchronizationContext.SetSynchronizationContext(null);body();results.Add(new{name,passed=true});}catch(Exception e){Environment.ExitCode=1;results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name){var s=new Settings(Path.Combine(root,name+".ini")){OutputFolder=Path.Combine(root,name),CaptureTarget="Rectangle",Mode="화면만",SystemAudio=false,Microphone=false,Webcam=false,Cursor=false,ScreenshotCursor=false,ToolsFolder=Path.GetFullPath("outputs/FreedomSnapRec/tools")};Directory.CreateDirectory(s.OutputFolder);return s;}
        L.Load("ko-KR");
        Check("Defaults, seven profiles, INI roundtrip, snapshot and malformed profile fallback",()=>{
            var s=Config("settings");Require(s.DirectXScreenshotKey==""&&s.FullScreenScreenshotKey=="","Shortcut defaults");
            var rules=CaptureFileNames.Read(s.FileNameProfiles);Require(rules.Count==7&&rules.Values.All(r=>r.UseBase),"Inheritance defaults");
            Require(string.Join(",",rules.Values.Select(r=>r.Prefix))=="dx,reg,rcut,ful,dx,act,acti","Prefixes");
            foreach(var k in rules.Keys.ToArray())rules[k]=rules[k] with{Prefix="test"+k,UseBase=false,Digits=5};s.FileNameProfiles=CaptureFileNames.Write(rules);s.Save();var loaded=new Settings(s.ConfigPath);
            Require(loaded.FileNameProfiles==s.FileNameProfiles&&loaded.FullScreenScreenshotKey==s.FullScreenScreenshotKey,"INI roundtrip");var snap=s.Snapshot();s.FileNameProfiles="{}";Require(CaptureFileNames.Read(snap.FileNameProfiles).Values.All(r=>!r.UseBase&&r.Digits==5),"Snapshot changed");
            s.FullScreenScreenshotKey="Ctrl+Shift+A";s.Save();
            Require(new Settings(s.ConfigPath).FullScreenScreenshotKey=="Ctrl+Shift+A","Existing full-screen shortcut");
            Require(CaptureFileNames.Read("broken").Values.All(r=>r.UseBase),"Malformed fallback");Require(CaptureFileNames.Read("{\"Region\":{\"Prefix\":\"../bad\"}}")[CaptureNameKind.Region].Prefix=="reg","Invalid rule fallback");
        });
        Check("Effective recording names and actual PNG/JPG files for every screenshot type",()=>{
            var s=Config("files");s.RecordingPrefix="basevideo";s.ScreenshotPrefix="baseimage";var rules=CaptureFileNames.Read(s.FileNameProfiles);
            Require(CaptureFileNames.Recording(s).Prefix=="basevideo","Base recording");s.CaptureTarget="GameWindow";Require(CaptureFileNames.Recording(s).Prefix=="basevideo","Inherited DX");
            foreach(var k in rules.Keys.ToArray())rules[k]=rules[k] with{UseBase=false};s.FileNameProfiles=CaptureFileNames.Write(rules);Require(CaptureFileNames.Recording(s).Prefix=="dx","Custom DX");s.Mode="소리만";Require(CaptureFileNames.Recording(s).Prefix=="basevideo","Audio inherited DX incorrectly");
            var pixels=Enumerable.Repeat((byte)180,16*16*4).ToArray();foreach(var k in rules.Keys.Where(k=>k!=CaptureNameKind.DirectXRecording))foreach(var ext in new[]{"PNG","JPG"}){
                var request=ScreenshotService.Prepare(s,new Rectangle(0,0,16,16),s.OutputFolder,false,"DesktopDuplication") with{Format=ext};request=CaptureFileNames.Apply(request,s,k);var path=ScreenshotService.Save(request,pixels,DateTime.Now);Require(Path.GetFileName(path).StartsWith(rules[k].Prefix),"Wrong saved prefix "+k);using var image=new Bitmap(path);Require(image.Size==new Size(16,16),"Image dimensions");
            }
        });
        foreach(string language in new[]{"ko-KR","en-US"})Check("Naming controls, inheritance, preview alignment, save and reset "+language,()=>{
            L.Load(language);var s=Config(language);s.Language=language;using(var form=new EncoderSettingsForm(s)){
                form.Show();form.Tabs.SelectedTab=(TabPage)form.Pages[2].Parent!;Application.DoEvents();
                Require(form.NameEditors.Count==7&&form.RecordingDateFormat.DropDownWidth>form.RecordingDateFormat.Width,"Naming editors and date dropdown");
                form.RecordingPrefix.Text="movie";form.ScreenshotPrefix.Text="picture";var e=form.NameEditors[CaptureNameKind.DirectXRecording];Require(!e.Prefix.Enabled&&e.Preview.Text.Contains("movie"),"Inherited preview");
                e.UseBase.Checked=false;e.Prefix.Text="game";e.Digits.Value=5;Require(e.Prefix.Enabled&&e.Preview.Text.Contains("game"),"Custom preview");e.UseBase.Checked=true;Require(e.Prefix.Text=="game"&&!e.Prefix.Enabled&&e.Preview.Text.Contains("movie"),"Toggle lost custom settings");e.UseBase.Checked=false;
                Require(ReferenceEquals(form.RecordingPrefix.Parent,form.RecordingNamePreview.Parent)&&form.RecordingPrefix.Left==form.RecordingNamePreview.Left,"Preview alignment: "+form.RecordingPrefix.Left+" / "+form.RecordingNamePreview.Left);form.SaveValues();
            }
            var applied=CaptureFileNames.Effective(s,CaptureNameKind.DirectXRecording);
            Require(applied.Prefix=="game"&&applied.Digits==5&&!File.Exists(s.ConfigPath),"Profile applied in memory");
            s.Save();var loaded=new Settings(s.ConfigPath);
            Require(CaptureFileNames.Effective(loaded,CaptureNameKind.DirectXRecording).Prefix=="game"&&CaptureFileNames.Effective(loaded,CaptureNameKind.DirectXRecording).Digits==5,"Saved profile");
            using var reset=new EncoderSettingsForm(loaded);reset.ResetNameTab();Require(reset.NameEditors.Values.All(e=>e.UseBase.Checked&&!e.Prefix.Enabled),"Reset inheritance");
        });
        L.Load("ko-KR");
        Check("DirectX handler saves with its own configured name",()=>{
            var s=Config("routes");var rules=CaptureFileNames.Read(s.FileNameProfiles);foreach(var k in rules.Keys.ToArray())rules[k]=rules[k] with{UseBase=false};s.FileNameProfiles=CaptureFileNames.Write(rules);
            using var main=new MainForm(s,preview:true);main.Show();Application.DoEvents();s.CaptureTarget="GameWindow";s.GameWindowAutoDetect=false;s.CaptureWindowHandle=123456;s.CaptureWindowProcessId=555;
            main.DirectXFrameSource=(_,reserve,_)=>{Require(reserve(16*16*4),"Queue");return new(new(0,0,16,16),new byte[16*16*4],false);};Call(main,"RequestDirectXScreenshot",false);Wait(main.ScreenshotTask!);Require(Directory.GetFiles(s.OutputFolder,"dx*.png").Length==1,"DX routing");main.Close();
        });
        Check("Full-screen hotkey dispatch uses chosen monitor bounds, cursor and custom prefix without changing target",()=>{
            var s=Config("fullscreen");s.CaptureTarget="GameWindow";var rules=CaptureFileNames.Read(s.FileNameProfiles);rules[CaptureNameKind.FullScreen]=rules[CaptureNameKind.FullScreen] with{UseBase=false};s.FileNameProfiles=CaptureFileNames.Write(rules);
            using var main=new MainForm(s,preview:true);main.Show();Application.DoEvents();s.CaptureTarget="GameWindow";int calls=0;var bounds=new Rectangle(-1200,20,32,24);main.FullScreenBoundsSource=()=>bounds;
            main.ScreenshotFrameSource=request=>{Require(request.Area==bounds&&request.Window==IntPtr.Zero&&request.CaptureApi=="DesktopDuplication"&&!request.Cursor,"Wrong request");calls++;return new byte[32*24*4];};
            var msg=Message.Create(main.Handle,0x312,new IntPtr(31),IntPtr.Zero);typeof(MainForm).GetMethod("WndProc",Flags)!.Invoke(main,[msg]);Require(main.ScreenshotTask is not null,"No dispatch");Wait(main.ScreenshotTask!);Require(calls==1&&s.CaptureTarget=="GameWindow","Target changed");Require(Directory.GetFiles(s.OutputFolder,"ful*.png").Length==1,"No full-screen file");main.Close();
        });
        Check("Error log starts 33 pixels below status and remains within monitor working area",()=>{
            using var main=new MainForm(Config("log"),preview:true);main.StartPosition=FormStartPosition.Manual;main.Location=Screen.PrimaryScreen!.WorkingArea.Location+new Size(20,20);main.Show();Application.DoEvents();var log=main.ShowNotification("Test","Position");var work=Screen.FromRectangle(main.Bounds).WorkingArea;Require(work.Contains(log.Bounds)&&log.Bounds==WindowPlacement.WarningBounds(main.Bounds,log.Size,work),"Warning work area");log.Close();main.Close();
        });
    }
}

