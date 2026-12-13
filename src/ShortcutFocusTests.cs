using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class ShortcutFocusTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,int message,IntPtr w,IntPtr l);
    static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,Flags)!.GetValue(o)!;
    static void Set(object o,string n,object? value)=>o.GetType().GetField(n,Flags)!.SetValue(o,value);
    static void Click(HotkeyBox box){box.Focus();typeof(HotkeyBox).GetMethod("OnMouseDown",Flags)!.Invoke(box,new object[]{new MouseEventArgs(MouseButtons.Left,1,5,5,0)});}
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action test){try{test();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"shortcut-focus-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        foreach(bool space in new[]{true,false})Check("Duplicate notice closed with "+(space?"Space":"close")+": first field focus restored in both immediate and queued activation",()=>
        {
            var path=Path.Combine(directory,space?"space.ini":"close.ini");var settings=new Settings(path){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",ActiveWindowScreenshotKey=""};
            using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(main,"inputs");
            using var owner=main.CreateTargetShortcutDialog();Set(main,"shortcutDialog",owner);owner.Show();Application.DoEvents();var first=(HotkeyBox)inputs["LocalSelectAreaKey"];
            owner.Activated+=(s,e)=>first.Focus();int editIndex=0;
            foreach(var item in new[]{("LocalRectangleAreaKey",Keys.F3,"LocalDisplayMenuKey"),("AudioM4aKey",Keys.F4,"LocalWindowMenuKey"),("LocalAudioM4aKey",Keys.F1,"LocalSelectAreaKey")})
            {
                var edited=(HotkeyBox)inputs[item.Item1];bool seen=false,timedOut=false;var deadline=DateTime.UtcNow.AddSeconds(5);
                using var timer=new System.Windows.Forms.Timer{Interval=20};timer.Tick+=(s,e)=>
                {
                    var notice=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f!=main&&f!=owner&&f.Text==L.T("hotkeys.title"));if(notice==null)return;
                    if(DateTime.UtcNow>deadline){timedOut=true;notice.Close();return;}if(seen)return;seen=true;
                    notice.FormClosed+=(s,e)=>{first.Focus();owner.BeginInvoke(new Action(()=>first.Focus()));};
                    var text=notice.Controls.OfType<TextBoxBase>().Single();text.Focus();
                    if(space)PostMessage(text.Handle,0x100,(IntPtr)Keys.Space,IntPtr.Zero);else notice.Close();
                };
                Click(edited);timer.Start();edited.AcceptKey(item.Item2);timer.Stop();Application.DoEvents();
                if(!seen||timedOut)throw new Exception($"Notice missing or failed to close: {item.Item1}, seen={seen}, timedOut={timedOut}");
                if(inputs.Values.OfType<HotkeyBox>().Any(box=>Field<bool>(box,"capturing")||box.Focused)||Field<bool>(main,"capturingKey"))throw new Exception("A shortcut field returned to capture/focus: "+item.Item1);
                var loaded=new Settings(path);if((string?)typeof(Settings).GetField(item.Item1)!.GetValue(loaded)!=item.Item2.ToString()||(string?)typeof(Settings).GetField(item.Item3)!.GetValue(loaded)!="")throw new Exception("Saved assignment changed");
                if(edited.Text!=item.Item2.ToString()||((HotkeyBox)inputs[item.Item3]).Text!=L.T("ui.114"))throw new Exception("Displayed assignment changed");
                Click(edited);if(!Field<bool>(edited,"capturing"))throw new Exception("Deliberate click no longer starts capture");edited.AcceptKey(Keys.Control|(Keys.F13+editIndex++));Application.DoEvents();
            }
            Set(main,"shortcutDialog",null);owner.Close();main.Close();
        });
        Check("Notice in main window clears every field; guard is released for next input",()=>
        {
            using var main=new MainForm(new Settings(Path.Combine(directory,"main.ini")),preview:true);main.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(main,"inputs");var first=(HotkeyBox)inputs["StartKey"];var edited=(HotkeyBox)inputs["PauseKey"];
            main.Activated+=(s,e)=>first.Focus();bool seen=false;
            using var timer=new System.Windows.Forms.Timer{Interval=20};timer.Tick+=(s,e)=>{var notice=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f!=main);if(notice==null||seen)return;seen=true;notice.FormClosed+=(s,e)=>main.BeginInvoke(new Action(()=>first.Focus()));notice.Close();};
            Click(edited);timer.Start();edited.AcceptKey(Keys.Alt|Keys.D2);timer.Stop();Application.DoEvents();
            if(!seen||inputs.Values.OfType<HotkeyBox>().Any(b=>Field<bool>(b,"capturing")||b.Focused))throw new Exception("Main fields not cleared");
            Click(first);if(!Field<bool>(first,"capturing"))throw new Exception("Focus guard leaked");first.AcceptKey(Keys.Control|Keys.F11);main.Close();
        });
        Check("Button, dialog title and source hints use the quoted new name",()=>
        {
            using var main=new MainForm(new Settings(Path.Combine(directory,"name.ini")),preview:true);main.Show();Application.DoEvents();const string name="'녹화 대상' 단축키 설정";
            if(Field<Button>(main,"targetShortcutButton").Text!=name)throw new Exception("Button text");using var dialog=main.CreateTargetShortcutDialog();if(dialog.Text!=name)throw new Exception("Dialog text");
            var inputs=Field<Dictionary<string,Control>>(main,"inputs");foreach(string key in new[]{"SystemAudio","Microphone","Webcam","Cursor"})if(!((SourceToggle)inputs[key]).HintText.Contains(name))throw new Exception("Old tooltip name");main.Close();
        });
    }
}
