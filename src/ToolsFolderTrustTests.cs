using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace FreedomSnapRec;
// Nothing here runs a tool. The share below does not exist; it is on this PC so that the
// few file-system questions about it fail at once instead of searching the network.
internal static class ToolsFolderTrustTests
{
    const string Share=@"\\localhost\snaprec-missing\tools";
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);L.Load("ko-KR");var results=new List<object>();
        void Check(string name,Action action)
        {
            try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});Environment.ExitCode=1;}
            File.WriteAllText(Path.Combine(directory,"tools-folder-trust-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        }
        void Need(bool condition,string message){if(!condition)throw new Exception(message);}
        string root=AppContext.BaseDirectory,local=Path.Combine(directory,"local-tools");Directory.CreateDirectory(local);
        Settings Config(string name,string tools)=>new(Path.Combine(directory,name+".ini")){ToolsFolder=ToolPaths.Store(tools,root),OutputFolder=directory,WebcamShowPreview=false,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
        bool Never(string location)=>throw new Exception("Asked about "+location);
        bool Same(string? a,string b)=>a is not null&&Path.TrimEndingDirectorySeparator(a).Equals(Path.TrimEndingDirectorySeparator(b),StringComparison.OrdinalIgnoreCase);
        string Shortcut(string name,string target)
        {
            string path=Path.Combine(directory,name+".lnk");File.Delete(path);
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",throwOnError:true)!)!;
            try{dynamic link=shell.CreateShortcut(path);link.TargetPath=target;link.Save();System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link);}
            finally{System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);}
            return path;
        }
        Check("Network locations are recognised from the text alone",()=>
        {
            string system=Path.GetPathRoot(Environment.SystemDirectory)!;
            foreach(string path in new[]{Share,Share+@"\",@"\\?\UNC\server\share\tools",@"\\?\GLOBALROOT\Device\Mup\server\share",@"\\.\pipe\tools"})Need(ToolsFolderTrust.IsNetwork(path),"Not network: "+path);
            foreach(string path in new[]{system+"tools",@"\\?\"+system+"tools",local})Need(!ToolsFolderTrust.IsNetwork(path),"Network: "+path);
            Need(ToolsFolderTrust.NetworkLocation(ToolPaths.DefaultFolder,root) is null,"Default folder");
            Need(ToolsFolderTrust.NetworkLocation(local,root) is null,"Local folder");
            Need(Same(ToolsFolderTrust.NetworkLocation("//localhost/snaprec-missing/tools/",root),Share),"Forward slashes");
            Need(Same(ToolsFolderTrust.NetworkLocation(Share+@"\..\tools\",root),Share),"Relative segments");
        });
        Check("A local shortcut to a network folder is treated as that folder",()=>
        {
            string remote=Shortcut("remote",Share),near=Shortcut("near",local);
            foreach(string text in new[]{remote,remote[..^4],remote[..^4]+@"\"})Need(Same(ToolsFolderTrust.NetworkLocation(text,root),Share),"Shortcut target: "+text);
            Need(ToolsFolderTrust.NetworkLocation(near,root) is null,"Local shortcut asked");
            Need(Same(ToolPaths.Resolve(near[..^4]+@"\",root),local),"Local shortcut no longer resolves");
        });
        Check("Consent is bound to the folder and to this Windows account",()=>
        {
            string approval=ToolsFolderTrust.Approve(Share);Need(approval.Length>0,"No approval");
            foreach(string same in new[]{Share,Share+@"\",Share.ToUpperInvariant()})Need(ToolsFolderTrust.IsApproved(same,approval),"Rejected "+same);
            Need(!ToolsFolderTrust.IsApproved(@"\\localhost\other\tools",approval),"Other folder accepted");
            byte[] identity=Encoding.UTF8.GetBytes(Share.ToUpperInvariant());
            string plain=Convert.ToBase64String(identity),otherPurpose=Convert.ToBase64String(ProtectedData.Protect(identity,Encoding.UTF8.GetBytes("other"),DataProtectionScope.CurrentUser));
            char[] changed=approval.ToCharArray();int middle=changed.Length/2;changed[middle]=changed[middle]=='A'?'B':'A';
            foreach(string forged in new[]{"","yes","True",plain,otherPurpose,new string(changed),new string('A',9000)})Need(!ToolsFolderTrust.IsApproved(Share,forged),"Forged approval accepted: "+forged[..Math.Min(12,forged.Length)]);
        });
        Check("Startup asks once; No restores the default folder and Yes is remembered",()=>
        {
            var asked=new List<string>();var refused=Config("refused",Share);
            ToolsFolderTrust.Confirm(refused,location=>{asked.Add(location);return false;});
            Need(asked.Count==1&&Same(asked[0],Share),"Question");Need(refused.ToolsFolder==ToolPaths.DefaultFolder&&refused.ToolsFolderApproval=="","Folder kept after No");
            ToolsFolderTrust.Confirm(refused,Never);
            var accepted=Config("accepted",Share);string before=accepted.ToolsFolder;
            ToolsFolderTrust.Confirm(accepted,location=>{asked.Add(location);return true;});
            Need(asked.Count==2&&accepted.ToolsFolder==before&&accepted.ToolsFolderApproval.Length>0,"Yes");
            ToolsFolderTrust.Confirm(accepted,Never);
            foreach(string folder in new[]{ToolPaths.DefaultFolder,local}){var s=Config("local",folder);ToolsFolderTrust.Confirm(s,Never);Need(s.ToolsFolderApproval=="","Local approval");}
            var linked=Config("linked",Shortcut("linked",Share));ToolsFolderTrust.Confirm(linked,location=>{asked.Add(location);return false;});
            Need(asked.Count==3&&Same(asked[2],Share)&&linked.ToolsFolder==ToolPaths.DefaultFolder,"Shortcut to a network folder");
        });
        Check("A program started from a share does not ask about its own folder",()=>
        {
            const string server=@"\\localhost\snaprec-missing\";string app=server+@"app\";
            foreach(string text in new[]{ToolPaths.DefaultFolder,@".\",app+"tools",app.ToUpperInvariant()+@"TOOLS\"})Need(ToolsFolderTrust.NetworkLocation(text,app) is null,"Own folder asked: "+text);
            Need(ToolsFolderTrust.NetworkLocation(ToolPaths.DefaultFolder,server) is null,"Program at the top of a share");
            foreach(string text in new[]{@"..\tools\",@".\..\app2\tools\",server+"app2",@"\\localhost\other\app\tools"})Need(ToolsFolderTrust.NetworkLocation(text,app) is not null,"Outside folder not asked: "+text);
            var own=Config("own",ToolPaths.DefaultFolder);ToolsFolderTrust.Confirm(own,Never,app);Need(own.ToolsFolder==ToolPaths.DefaultFolder&&own.ToolsFolderApproval=="","Default folder changed");
            // After No the default folder is used, and it must not raise the question again.
            var outside=Config("outside",Share);int count=0;ToolsFolderTrust.Confirm(outside,_=>{count++;return false;},app);ToolsFolderTrust.Confirm(outside,Never,app);
            Need(count==1&&outside.ToolsFolder==ToolPaths.DefaultFolder,"No");
        });
        // The administrative share is the only network path to a real folder on this PC; it needs an elevated account.
        string full=Path.GetFullPath(directory),shared=@"\\localhost\"+full[0]+"$"+full[2..];
        if(Directory.Exists(shared))Check("A shortcut inside a shared program folder is judged by its target",()=>
        {
            Shortcut("leaves",Share);Shortcut("stays",Path.Combine(shared,"local-tools"));
            Need(Same(ToolsFolderTrust.NetworkLocation(@".\leaves\",shared),Share),"Shortcut out of the program folder not asked");
            Need(ToolsFolderTrust.NetworkLocation(@".\stays\",shared) is null,"Shortcut inside the program folder asked");
        });
        Check("The settings file keeps consent only for the approved folder",()=>
        {
            var plain=Config("plain",local);plain.Save();Need(!File.ReadAllText(plain.ConfigPath).Contains("ToolsFolderApproval"),"Key written for a local folder");
            var s=Config("saved",Share);ToolsFolderTrust.Confirm(s,_=>true);s.Save();
            string text=File.ReadAllText(s.ConfigPath);Need(text.Contains("ToolsFolderApproval="),"Not saved");
            var loaded=new Settings(s.ConfigPath);Need(Same(loaded.ToolsFolder,Share),"Folder");ToolsFolderTrust.Confirm(loaded,Never);
            loaded.Save();ToolsFolderTrust.Confirm(new Settings(s.ConfigPath),Never);
            // Someone else's file: the same approval text with another folder, and no approval at all.
            foreach(string foreign in new[]{text.Replace("snaprec-missing","snaprec-other"),string.Join('\n',text.Split('\n').Where(line=>!line.StartsWith("ToolsFolderApproval=")))})
            {
                string path=Path.Combine(directory,"foreign.ini");File.WriteAllText(path,foreign);int count=0;var other=new Settings(path);
                Need(ToolsFolderTrust.IsNetwork(ToolPaths.Normalize(other.ToolsFolder,root)),"Fixture");
                ToolsFolderTrust.Confirm(other,_=>{count++;return false;});Need(count==1&&other.ToolsFolder==ToolPaths.DefaultFolder,"Foreign settings file was not questioned");
            }
            loaded.ResetToDefaults();Need(loaded.ToolsFolder==ToolPaths.DefaultFolder&&loaded.ToolsFolderApproval=="","Reset");
        });
        Check("Choosing the folder in the settings window records or clears consent",()=>
        {
            var s=Config("form",local);
            using(var form=new EncoderSettingsForm(s)){form.ToolsFolder.Text=Share+@"\";form.SaveValues();}
            Need(Same(s.ToolsFolder,Share)&&ToolsFolderTrust.IsApproved(Share,s.ToolsFolderApproval),"Not recorded");ToolsFolderTrust.Confirm(s,Never);
            using(var form=new EncoderSettingsForm(s)){form.ToolsFolder.Text=ToolPaths.Store(local,root);form.SaveValues();}
            Need(s.ToolsFolderApproval=="","Not cleared");
            s.ToolsFolder=ToolPaths.Store(Share,root);ToolsFolderTrust.Record(s);Need(ToolsFolderTrust.IsApproved(Share,s.ToolsFolderApproval),"Record");
        });
        foreach(string language in new[]{"en-US","ko-KR"})Check(language+": the question names the folder and No is the default",()=>
        {
            Need(L.Load(language) is null,"Language file");
            using var dialog=ToolsFolderTrust.CreateDialog(Share);
            string text=string.Join('\n',dialog.Controls.Cast<Control>().Select(c=>c.Text));
            Need(dialog.Text==L.T("tools.networkTitle")&&dialog.Text!="tools.networkTitle"&&dialog.Text.Length>0,"Title");
            Need(text.Contains(Share)&&text.Contains("ffmpeg.exe")&&text.Contains(@".\tools\"),"Text: "+text);
            Need(dialog.AcceptButton is Button{DialogResult:DialogResult.No}&&dialog.CancelButton is Button{DialogResult:DialogResult.No}&&dialog.ShowInTaskbar,"Default button");
            dialog.Show();Application.DoEvents();
            var box=dialog.Controls.OfType<RichTextBox>().Single();
            Need(box.GetPositionFromCharIndex(Math.Max(0,box.TextLength-1)).Y+box.Font.Height<=box.ClientSize.Height,"Text does not fit");
            using(var image=new Bitmap(dialog.Width,dialog.Height)){dialog.DrawToBitmap(image,new Rectangle(Point.Empty,dialog.Size));image.Save(Path.Combine(directory,"dialog-"+language+".png"));}
            dialog.Close();
        });
        L.Load("ko-KR");
    }
}
