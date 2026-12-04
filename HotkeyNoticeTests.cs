using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class HotkeyNoticeTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,int message,IntPtr w,IntPtr l);
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,Flags)!.GetValue(o)!;
    static void Set(object o,string name,object value)=>o.GetType().GetField(name,Flags)!.SetValue(o,value);
    static void Call(object o,string name)=>o.GetType().GetMethod(name,Flags)!.Invoke(o,null);
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}finally{L.Load("ko-KR");}File.WriteAllText(Path.Combine(directory,"hotkey-notice-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name){var value=new Settings(Path.Combine(directory,name+".ini")){AllowOverlappingHotkeys=false,ToolsFolder=Path.GetFullPath("outputs/FreedomSnapRec/tools")};foreach(string key in Settings.GlobalHotkeyFields)typeof(Settings).GetField(key)!.SetValue(value,"");return value;}
        Check("Aggregated startup notice / exact orange background / normal text / suppress repeats / success and clear restore",()=>
        {
            var settings=Config("aggregate");settings.StartKey="Ctrl+Alt+Shift+F19";settings.SelectAreaKey="Ctrl+Alt+Shift+F20";
            using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(main,"inputs");var first=(HotkeyBox)inputs["StartKey"];var second=(HotkeyBox)inputs["SelectAreaKey"];var normal=first.BackColor;var secondNormal=second.BackColor;
            int notices=0;string last="";main.HotkeyFailureNotice=text=>{notices++;last=text;};main.RegisterHotkey=(h,id,m,k)=>false;Set(main,"preview",false);Call(main,"RegisterKeys");
            if(notices!=1||!last.Contains("F19")||!last.Contains("F20")||first.BackColor.ToArgb()!=Color.FromArgb(255,158,62).ToArgb()||second.BackColor.ToArgb()!=first.BackColor.ToArgb()||first.ForeColor!=SystemColors.WindowText)throw new Exception("Startup aggregation/color");
            var lines=last[L.T("hotkeys.registrationFailure").Length..].ReplaceLineEndings("\n").Split('\n');if(lines.Length!=2||lines.Any(line=>!line.StartsWith("- ")))throw new Exception("Missing list prefixes");
            Call(main,"RegisterKeys");if(notices!=1)throw new Exception("Repeated startup notice");main.CommitShortcut("StartKey","Ctrl+Alt+Shift+F21");Call(main,"RegisterKeys");if(notices!=2||!last.Contains("F21")||last.Contains("F20"))throw new Exception("New-key notice");
            main.RegisterHotkey=(h,id,m,k)=>true;Call(main,"RegisterKeys");if(first.BackColor!=normal||second.BackColor!=secondNormal)throw new Exception($"Success did not restore: expected={normal} ({normal.ToArgb():X8}), first={first.BackColor} ({first.BackColor.ToArgb():X8}), second={second.BackColor} ({second.BackColor.ToArgb():X8})");Field<List<int>>(main,"hotkeys").Clear();main.RegisterHotkey=(h,id,m,k)=>false;Call(main,"RegisterKeys");main.CommitShortcut("StartKey","");Call(main,"RegisterKeys");if(first.BackColor!=normal)throw new Exception("Clear did not restore");Set(main,"preview",true);main.Close();
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": Windows conflict opens a modeless log and registration recovers",()=>{
            L.Load(code);using var reservation=new Form();_=reservation.Handle;if(!Native.RegisterHotKey(reservation.Handle,500,0x4007,135))throw new Exception("Could not reserve F24");
            try{
                var settings=Config("native-"+code);settings.Language=code;settings.StartKey="Ctrl+Alt+Shift+F24";using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();Set(main,"preview",false);Call(main,"RegisterKeys");
                var log=Field<NotificationForm>(main,"recordingWarningWindow");if(log.Modal||!main.Enabled||Field<bool>(main,"editingEncoderSettings")||!log.Details.Text.Contains("F24"))throw new Exception("Log blocked main or omitted conflict");
                var box=(HotkeyBox)Field<Dictionary<string,Control>>(main,"inputs")["StartKey"];if(box.BackColor.ToArgb()!=Color.FromArgb(255,158,62).ToArgb())throw new Exception("Conflict color");
                Native.UnregisterHotKey(reservation.Handle,500);Call(main,"RegisterKeys");if(box.BackColor.ToArgb()==Color.FromArgb(255,158,62).ToArgb()||!Field<List<int>>(main,"hotkeys").Contains(1))throw new Exception("Registration recovery");
                var message=Message.Create(log.Handle,0x100,(IntPtr)Keys.Space,IntPtr.Zero);typeof(NotificationForm).GetMethod("ProcessCmdKey",Flags)!.Invoke(log,new object[]{message,Keys.Space});if(!log.IsDisposed&&log.Visible)throw new Exception("Space did not close log");Set(main,"preview",true);main.Close();
            }finally{Native.UnregisterHotKey(reservation.Handle,500);}
        });
        Check("Duplicate-cleared notice uses shared log; ordinary text still closes with Space",()=>{
            using var main=new MainForm(Config("duplicate"),preview:true);main.Show();Application.DoEvents();main.CommitShortcut("StartKey","Alt+2");main.CommitShortcut("SelectAreaKey","Alt+2");Call(main,"ShowShortcutNotice");
            var log=Field<NotificationForm>(main,"recordingWarningWindow");if(log.Modal||!main.Enabled)throw new Exception("Duplicate notice is modal");log.Close();
            using var ordinary=HelpService.CreateTextDialog("ordinary","Keep existing behavior");ordinary.Show();Application.DoEvents();var message=Message.Create(ordinary.Handle,0x100,(IntPtr)Keys.Space,IntPtr.Zero);typeof(Form).GetMethod("ProcessCmdKey",Flags)!.Invoke(ordinary,new object[]{message,Keys.Space});if(!ordinary.IsDisposed&&ordinary.Visible)throw new Exception("General dialog did not close");main.Close();
        });
    }
}
