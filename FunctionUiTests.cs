using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class FunctionUiTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,Flags)!.GetValue(o)!;
    static void Set(object o,string name,object value)=>o.GetType().GetField(name,Flags)!.SetValue(o,value);
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"function-ui-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name,string language="ko-KR")=>new(Path.Combine(directory,name+".ini")){Language=language,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",ActiveWindowScreenshotKey="",SelectAreaKey=""};
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": two-line visibility / saved-area layout / doubled menu / open submenus / toggles",()=>
        {
            using var form=new MainForm(Config(code,code),preview:true);form.ShowInTaskbar=false;form.Show();Application.DoEvents();
            var area=Field<AreaForm>(form,"area");var inputs=Field<Dictionary<string,Control>>(form,"inputs");var presets=Field<ComboBox>(form,"presets");var toggle=Field<CheckBox>(form,"areaToggleButton");var row=(TableLayoutPanel)presets.Parent!;
            if(!toggle.Text.Contains('\n')||row.GetRowSpan(toggle)!=2||presets.Right>toggle.Left||toggle.Right>row.Width)throw new Exception("Visibility/saved-area layout");
            if(presets.Width!=350||row.GetRow(presets)!=0||row.GetColumn(toggle)!=2)throw new Exception("Saved-area placement");
            form.BuildTargetMenu();var menu=Field<ContextMenuStrip>(form,"targetMenu");
            foreach(var item in menu.Items.OfType<ToolStripMenuItem>())
            {
                using var baseline=new ToolStripMenuItem(item.Text,item.Image){Font=item.Font};using var owner=new ContextMenuStrip();owner.Items.Add(baseline);
                int normal=baseline.GetPreferredSize(Size.Empty).Height;
                if(item.Height!=normal*2||item.TextAlign!=ContentAlignment.MiddleLeft||item.ImageAlign!=ContentAlignment.MiddleCenter)throw new Exception($"Menu size {item.Text}: {item.Height} / {normal}");
            }
            for(int n=0;n<4;n++)if(!menu.Items[n].Text!.Contains($"F{n+1}"))throw new Exception("Missing menu function key");
            if(!menu.Items[5].Text!.Contains("F5"))throw new Exception("Missing MP3 F5");
            form.HandleFunctionKey(Keys.F3);Application.DoEvents();var displays=(ToolStripMenuItem)menu.Items[2];if(!menu.Visible||!displays.DropDown.Visible)throw new Exception("F3 submenu not open");
            using(var image=new Bitmap(menu.Width,menu.Height)){menu.DrawToBitmap(image,menu.ClientRectangle);image.Save(Path.Combine(directory,code+"-target-menu.png"));}
            ((ToolStripMenuItem)displays.DropDownItems[0]).PerformClick();menu.Close();form.HandleFunctionKey(Keys.F2);if(Field<Settings>(form,"settings").CaptureTarget!="Rectangle"||Field<Settings>(form,"settings").AreaHidden)throw new Exception("F2 rectangle restore");
            form.HandleFunctionKey(Keys.F4);Application.DoEvents();var windows=(ToolStripMenuItem)menu.Items[3];if(!menu.Visible||!windows.DropDown.Visible||windows.DropDownItems.Count==0)throw new Exception("F4 submenu not open");menu.Close();
            foreach(var pair in new[]{("SystemAudio",Keys.F6),("Microphone",Keys.F7),("Cursor",Keys.F9)}){var box=(CheckBox)inputs[pair.Item1];bool before=box.Checked;form.HandleFunctionKey(pair.Item2);if(box.Checked==before)throw new Exception("Toggle "+pair.Item1);form.HandleFunctionKey(pair.Item2);}
            var webcam=(CheckBox)inputs["Webcam"];bool old=webcam.Checked;bool enabled=webcam.Enabled;form.HandleFunctionKey(Keys.F8);if(webcam.Checked!=(enabled?!old:old))throw new Exception("Webcam enable guard");
            form.HandleFunctionKey(Keys.F5);if(Field<Settings>(form,"settings").CaptureTarget!="Audio"||Field<Settings>(form,"settings").AudioCodec!="MP3")throw new Exception("F5 target");form.HandleFunctionKey(Keys.F2);
            area.Hide();form.Refresh();Application.DoEvents();using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(directory,code+"-main.png"));}form.Close();
        });
        Check("F1 selection is modal / accepted bounds / reentry guard",()=>
        {
            using var form=new MainForm(Config("select"),preview:true);form.Show();var desired=new Rectangle(80,90,240,160);bool selected=false;
            using var timer=new System.Windows.Forms.Timer{Interval=30};timer.Tick+=(s,e)=>{var picker=Application.OpenForms.OfType<SelectionForm>().FirstOrDefault();if(picker==null)return;if(form.HandleFunctionKey(Keys.F1))throw new Exception("Selection reentered");selected=true;picker.SelectedArea=desired;picker.Close();};
            timer.Start();form.HandleFunctionKey(Keys.F1);timer.Stop();if(!selected||Field<Settings>(form,"settings").Area!=desired)throw new Exception("F1 area");form.Close();
        });
        Check("Local keys only on main/area / modifier and shortcut-edit guards / busy guard",()=>
        {
            using var form=new MainForm(Config("guard"),preview:true);form.Show();form.Activate();Application.DoEvents();
            var inputs=Field<Dictionary<string,Control>>(form,"inputs");var box=(CheckBox)inputs["SystemAudio"];bool old=box.Checked;
            if(!form.IsFunctionKeySurface(form)||!form.IsFunctionKeySurface(Field<AreaForm>(form,"area"))||form.IsFunctionKeySurface(null))throw new Exception("Main/area scope");
            using(var dialog=new Form()){if(form.IsFunctionKeySurface(dialog))throw new Exception("Other form intercepted");}
            if(!form.HandleFunctionKey(Keys.F6)||box.Checked==old)throw new Exception("Main local action");
            Set(form,"capturingKey",true);if(form.HandleFunctionKey(Keys.F6)||form.HandleFunctionKey(Keys.Control|Keys.F1))throw new Exception("Editing intercepted");Set(form,"capturingKey",false);
            if(form.HandleFunctionKey(Keys.Control|Keys.F1))throw new Exception("Modified key intercepted");
            bool current=box.Checked;Set(form,"session",new BusySession());try{form.HandleFunctionKey(Keys.F6);form.HandleFunctionKey(Keys.F3);if(box.Checked!=current||Field<ContextMenuStrip>(form,"targetMenu").Visible)throw new Exception("Busy changed");}finally{Set(form,"session",null!);}form.Close();
        });
        Check("Separate global area key: none default / immediate save / duplicate replacement / registration id8",()=>
        {
            var settings=Config("global");if(settings.SelectAreaKey!="")throw new Exception("Global default");settings.StartKey="Ctrl+Shift+F19";
            using var form=new MainForm(settings,preview:true);form.Show();Application.DoEvents();form.ShortcutNotice=_=>{};form.CommitShortcut("SelectAreaKey","Ctrl+Shift+F19");var loaded=new Settings(settings.ConfigPath);
            if(settings.StartKey!=""||loaded.StartKey!=""||loaded.SelectAreaKey!="Ctrl+Shift+F19")throw new Exception("Save/displacement");
            Set(form,"preview",false);var ids=new List<int>();form.RegisterHotkey=(h,id,m,k)=>{ids.Add(id);return false;};form.HotkeyFailureNotice=_=>{};
            typeof(MainForm).GetMethod("RegisterKeys",Flags)!.Invoke(form,null);if(!ids.SequenceEqual(new[]{8}))throw new Exception("Global key id");Set(form,"preview",true);form.Close();
        });
        Check("AAC and MP3 enable speaker only when all audio sources off and report status",()=>
        {
            using var form=new MainForm(Config("audio"),preview:true);form.Show();var inputs=Field<Dictionary<string,Control>>(form,"inputs");var system=(CheckBox)inputs["SystemAudio"];var mic=(CheckBox)inputs["Microphone"];
            foreach(var codec in new[]{"AAC","MP3"}){system.Checked=false;mic.Checked=false;form.SelectAudioOnly(codec);if(!system.Checked||mic.Checked||!Field<Label>(form,"status").Text.Contains(L.T("audioOnly.autoSpeaker")))throw new Exception("Audio auto-on "+codec);}
            system.Checked=false;mic.Checked=true;form.SelectAudioOnly("MP3");if(system.Checked||!mic.Checked)throw new Exception("Microphone ignored");form.Close();
        });
        L.Load("ko-KR");
    }
    static bool Filter(IMessageFilter filter,IntPtr hwnd,Keys key){var message=Message.Create(hwnd,0x100,(IntPtr)(int)key,IntPtr.Zero);return filter.PreFilterMessage(ref message);}
    sealed class BusySession:IRecordingSession
    {
        public bool Active=>true;public bool Paused=>false;public bool Finalizing=>false;public int Frames=>0;public TimeSpan Elapsed=>TimeSpan.Zero;
        public event Action<string>? Message{add{}remove{}}public event Action<bool,string>? Completed{add{}remove{}}
        public void Start(){}public void Stop(){}public void TogglePause(){}public void MoveArea(Rectangle r){}public void Dispose(){}
    }
}
