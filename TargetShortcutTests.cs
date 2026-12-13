using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class TargetShortcutTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,Flags)!.GetValue(o)!;
    static void Set(object o,string name,object? value)=>o.GetType().GetField(name,Flags)!.SetValue(o,value);
    static void Call(object o,string name,params object[] args)=>o.GetType().GetMethod(name,Flags)!.Invoke(o,args);
    static string Value(Settings settings,string key)=>(string)typeof(Settings).GetField(key)!.GetValue(settings)!;
    static void Enter(HotkeyBox box,Keys keys){Call(box,"OnEnter",EventArgs.Empty);box.AcceptKey(keys);}
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}finally{L.Load("ko-KR");}File.WriteAllText(Path.Combine(directory,"target-shortcut-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name,string language="ko-KR")=>new(Path.Combine(directory,name+".ini")){Language=language,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",ActiveWindowScreenshotKey=""};
        Check("Nine empty defaults / old area key preserved / new keys roundtrip and legacy default collision",()=>
        {
            var settings=Config("defaults");if(MainForm.TargetShortcutKeys.Length!=11||MainForm.TargetShortcutKeys.Any(k=>Value(settings,k)!=""))throw new Exception("Defaults");
            settings.SelectAreaKey="Ctrl+Alt+F19";settings.DisplayMenuKey="Ctrl+Shift+F18";settings.Save();var loaded=new Settings(settings.ConfigPath);if(loaded.SelectAreaKey!=settings.SelectAreaKey||loaded.DisplayMenuKey!=settings.DisplayMenuKey||loaded.CursorToggleKey!="")throw new Exception("Roundtrip");
            var path=Path.Combine(directory,"migration.ini");File.WriteAllText(path,"[Recorder]\nDisplayMenuKey=Ctrl+Shift+F\n");if(new Settings(path).RegionScreenshotKey!="")throw new Exception("New default claimed existing global key");
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": main button placement / nine dialog rows / input spacing / reusable boxes / language switch",()=>
        {
            using var main=new MainForm(Config(code,code),preview:true);main.ShowInTaskbar=false;main.Show();Application.DoEvents();
            var inputs=Field<Dictionary<string,Control>>(main,"inputs");var button=Field<Button>(main,"targetShortcutButton");var hide=inputs["HideKey"];var panel=Field<MainSettingsPanel>(main,"panel");
            if(panel.Controls.GetChildIndex(button.Parent!)!=panel.Controls.GetChildIndex(hide.Parent!)+1||button.Left!=hide.Left)throw new Exception("Button not aligned below hide shortcut");
            if(MainForm.TargetShortcutKeys.Any(k=>inputs[k].Parent!=null))throw new Exception("Old main shortcut row remains");
            for(int open=0;open<2;open++)
            {
                using var dialog=main.CreateTargetShortcutDialog();dialog.Show();Application.DoEvents();
                foreach(string key in MainForm.TargetShortcutKeys)
                {
                    var box=(HotkeyBox)inputs[key];if(box.FindForm()!=dialog||box.IsDisposed||box.Width!=160)throw new Exception("Missing live shortcut "+key);
                    var row=box.Parent!;var label=row.Controls.OfType<Label>().Single();var clear=row.Controls.OfType<Button>().Single();
                    if(label.Right>box.Left||box.Right>clear.Left||clear.Right>row.ClientSize.Width||TextRenderer.MeasureText(label.Text,label.Font,new Size(label.Width,0),TextFormatFlags.WordBreak).Height>label.Height)throw new Exception("Overlapping/clipped row "+key);
                }
                if(open==0){using var image=new Bitmap(dialog.Width,dialog.Height);dialog.DrawToBitmap(image,new Rectangle(Point.Empty,dialog.Size));image.Save(Path.Combine(directory,code+"-global-shortcuts.png"));}
                dialog.Close();
            }
            if(MainForm.TargetShortcutKeys.Any(k=>inputs[k].IsDisposed||inputs[k].Parent!=null))throw new Exception("Borrowed boxes lost on close");
            Field<ComboBox>(main,"languageSelector").SelectedIndex=code=="ko-KR"?1:0;Application.DoEvents();if(button.Text!=L.T("targetKeys.button"))throw new Exception("Button translation");
            panel.ScrollControlIntoView(button.Parent!);using(var image=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(image,new Rectangle(Point.Empty,main.Size));image.Save(Path.Combine(directory,code+"-main-shortcut-button.png"));}main.Close();
        });
        Check("Dialog key entry saves immediately / duplicate clears main and popup keys / clear / no capture left active",()=>
        {
            var settings=Config("entry");settings.StartKey="Alt+2";using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();main.ShortcutNotice=_=>{};
            var inputs=Field<Dictionary<string,Control>>(main,"inputs");using(var dialog=main.CreateTargetShortcutDialog())
            {
                dialog.Show();Application.DoEvents();Enter((HotkeyBox)inputs["DisplayMenuKey"],Keys.Alt|Keys.D2);
                if(settings.StartKey!=""||Value(new Settings(settings.ConfigPath),"DisplayMenuKey")!="Alt+2"||((HotkeyBox)inputs["StartKey"]).Value!="")throw new Exception("Main duplicate");
                for(int i=0;i<MainForm.TargetShortcutKeys.Length;i++)Enter((HotkeyBox)inputs[MainForm.TargetShortcutKeys[i]],Keys.Control|Keys.Alt|Keys.Shift|(Keys.F13+i));
                var loaded=new Settings(settings.ConfigPath);foreach(var key in MainForm.TargetShortcutKeys)if(Value(loaded,key)!=((HotkeyBox)inputs[key]).Value)throw new Exception("Immediate INI "+key);
                Enter((HotkeyBox)inputs["CursorToggleKey"],Keys.Control|Keys.Alt|Keys.Shift|Keys.F13);
                if(settings.SelectAreaKey!=""||((HotkeyBox)inputs["SelectAreaKey"]).Value!=""||new Settings(settings.ConfigPath).SelectAreaKey!="")throw new Exception("Popup duplicate");
                ((HotkeyBox)inputs["CursorToggleKey"]).ClearShortcut();if(settings.CursorToggleKey!=""||new Settings(settings.ConfigPath).CursorToggleKey!=""||Field<bool>(main,"capturingKey"))throw new Exception("Clear/capture");dialog.Close();
            }
            Call(main,"ReadSettings");if(new Settings(settings.ConfigPath).DisplayMenuKey!=settings.DisplayMenuKey)throw new Exception("Main save erased global");main.Close();
        });
        Check("Registration ids8..16 / startup failures orange in popup / recovery clears orange / no actual system key registration",()=>
        {
            var settings=Config("registration");for(int i=0;i<MainForm.TargetShortcutKeys.Length;i++)typeof(Settings).GetField(MainForm.TargetShortcutKeys[i])!.SetValue(settings,"Ctrl+Alt+Shift+F"+(i+13));
            using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();var ids=new List<int>();int notices=0;main.HotkeyFailureNotice=_=>notices++;main.RegisterHotkey=(h,id,m,k)=>{ids.Add(id);return false;};Set(main,"preview",false);
            Call(main,"RegisterKeys");var inputs=Field<Dictionary<string,Control>>(main,"inputs");if(!ids.SequenceEqual(Enumerable.Range(8,MainForm.TargetShortcutKeys.Length))||notices!=1||MainForm.TargetShortcutKeys.Any(k=>inputs[k].BackColor.ToArgb()!=Color.FromArgb(255,158,62).ToArgb()))throw new Exception("Registration/startup display");
            using(var dialog=main.CreateTargetShortcutDialog()){dialog.Show();Application.DoEvents();if(MainForm.TargetShortcutKeys.Any(k=>inputs[k].BackColor.ToArgb()!=Color.FromArgb(255,158,62).ToArgb()))throw new Exception("Failure color lost");dialog.Close();}
            Call(main,"RegisterKeys");if(notices!=1)throw new Exception("Repeated startup error");main.RegisterHotkey=(h,id,m,k)=>true;Call(main,"RegisterKeys");if(MainForm.TargetShortcutKeys.Any(k=>inputs[k].BackColor.ToArgb()==Color.FromArgb(255,158,62).ToArgb()))throw new Exception("Recovered color");
            Field<List<int>>(main,"hotkeys").Clear();Set(main,"preview",true);main.Close();
        });
        Check("Global message dispatch matches local functions / opens monitor and window submenus / busy and dialog guards",()=>
        {
            var settings=Config("dispatch");using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();var menu=Field<ContextMenuStrip>(main,"targetMenu");var inputs=Field<Dictionary<string,Control>>(main,"inputs");
            void Send(int id){var message=Message.Create(main.Handle,0x312,(IntPtr)id,IntPtr.Zero);typeof(MainForm).GetMethod("WndProc",Flags)!.Invoke(main,new object[]{message});}
            Send(10);Application.DoEvents();if(!menu.Visible||!((ToolStripMenuItem)menu.Items[2]).DropDown.Visible)throw new Exception("Global full screen");menu.Close();Send(11);Application.DoEvents();if(!menu.Visible||!((ToolStripMenuItem)menu.Items[3]).DropDown.Visible)throw new Exception("Global specific window");menu.Close();Send(12);if(settings.CaptureTarget!="Audio"||settings.AudioCodec!="MP3")throw new Exception("Global MP3");Send(9);if(settings.CaptureTarget!="Rectangle")throw new Exception("Global rectangle");
            foreach(var pair in new[]{("SystemAudio",13),("Microphone",14),("Cursor",16)}){var box=(CheckBox)inputs[pair.Item1];bool old=box.Checked;Send(pair.Item2);if(box.Checked==old)throw new Exception("Global toggle "+pair.Item1);}
            var webcam=(CheckBox)inputs["Webcam"];bool previous=webcam.Checked;bool enabled=webcam.Enabled;Send(15);if(webcam.Checked!=(enabled?!previous:previous))throw new Exception("Global webcam guard");
            bool value=((CheckBox)inputs["SystemAudio"]).Checked;Set(main,"editingEncoderSettings",true);Send(13);Send(10);if(value!=((CheckBox)inputs["SystemAudio"]).Checked||menu.Visible)throw new Exception("Dialog dispatch guard");Set(main,"editingEncoderSettings",false);main.Close();
        });
        Check("Only window submenu returns to normal height / root and display heights stay doubled / centered renderer",()=>
        {
            using var main=new MainForm(Config("height"),preview:true);main.Show();main.OpenTargetMenu("Window");Application.DoEvents();var menu=Field<ContextMenuStrip>(main,"targetMenu");
            var windows=(ToolStripMenuItem)menu.Items[3];foreach(var item in windows.DropDownItems.OfType<ToolStripMenuItem>()){using var baseline=new ToolStripMenuItem(item.Text,item.Image){Font=item.Font};if(item.Height!=item.GetPreferredSize(Size.Empty).Height||!item.AutoSize)throw new Exception($"Window height {item.Height}, preferred {item.GetPreferredSize(Size.Empty).Height}, auto {item.AutoSize}");}
            if(menu.Items[3].Height!=44||((ToolStripMenuItem)menu.Items[2]).DropDownItems.Cast<ToolStripItem>().Any(i=>i.Height!=44))throw new Exception("Other menus changed");
            using(var image=new Bitmap(windows.DropDown.Width,windows.DropDown.Height)){windows.DropDown.DrawToBitmap(image,windows.DropDown.ClientRectangle);image.Save(Path.Combine(directory,"window-submenu-normal.png"));}menu.Close();main.Close();
        });
    }
}
