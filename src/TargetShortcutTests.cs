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
        Check("Reselecting the same display cancels the start queued during capture",()=>
        {
            using var form=new MainForm(Config("pending-selection"),preview:true);
            form.Show();
            int sessions=0;
            form.RecordingSessionFactory=_=>{sessions++;throw new InvalidOperationException("Unexpected recording");};
            string display=Screen.PrimaryScreen!.DeviceName;
            form.SelectDisplay(display);
            Set(form,"capturingScreenshot",true);
            try
            {
                Call(form,"ToggleRecordingCore",true);
                if(Field<object?>(form,"recordingStartAfterScreenshot")==null)throw new Exception("No pending request");
                form.SelectDisplay(display);
            }
            finally{Set(form,"capturingScreenshot",false);}
            Call(form,"StartAfterScreenshot");
            if(sessions!=0||Field<object?>(form,"recordingStartAfterScreenshot")!=null||
               Field<Label>(form,"status").Text!=L.T("delay.cancelled"))
                throw new Exception("Superseded recording request survived");
        });
        Check("Target shortcut defaults / old area key preserved / new keys roundtrip and distinct screenshot default",()=>
        {
            var settings=Config("defaults");if(!MainForm.TargetShortcutKeys.SequenceEqual(new string[]{"SelectAreaKey","RectangleAreaKey","DisplayMenuKey","WindowMenuKey","AudioMp3Key","SystemAudioToggleKey","MicrophoneToggleKey","WebcamToggleKey","CursorToggleKey","AudioM4aKey","WebcamOnlyKey","TextOverlayToggleKey","DrawingToggleKey","AudioOpusKey","AudioWavKey","WindowClientMenuKey","FpsDisplayKey","GameWindowMenuKey","PointerDisplayKey","ActiveWindowTargetKey","ActiveWindowClientTargetKey"})||MainForm.TargetShortcutKeys.Any(k=>Value(settings,k)!=""))throw new Exception("Defaults");
            settings.SelectAreaKey="Ctrl+Alt+F19";settings.DisplayMenuKey="Ctrl+Shift+F18";settings.Save();var loaded=new Settings(settings.ConfigPath);if(loaded.SelectAreaKey!=settings.SelectAreaKey||loaded.DisplayMenuKey!=settings.DisplayMenuKey||loaded.CursorToggleKey!="")throw new Exception("Roundtrip");
            var path=Path.Combine(directory,"migration.ini");File.WriteAllText(path,"[Recorder]\nDisplayMenuKey=Ctrl+Shift+F\n");if(new Settings(path).RegionScreenshotKey!="Ctrl+Shift+R")throw new Exception("Unexpected screenshot default");
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": main button placement / target rows / input spacing / reusable boxes / language switch",()=>
        {
            using var main=new MainForm(Config(code,code),preview:true);main.ShowInTaskbar=false;main.Show();Application.DoEvents();
            var inputs=Field<Dictionary<string,Control>>(main,"inputs");var button=Field<Button>(main,"targetShortcutButton");var hide=inputs["HideKey"];var panel=Field<MainSettingsPanel>(main,"panel");
            if(button.Parent?.Parent!=panel||!button.Parent.ClientRectangle.Contains(button.Bounds))throw new Exception("Shortcut button clipped");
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
        Check("Dialog key entry saves on request / duplicates preserve existing assignments / clear / no capture left active",()=>
        {
            var settings=Config("entry");settings.StartKey="Alt+2";using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();main.ShortcutNotice=_=>{};
            var inputs=Field<Dictionary<string,Control>>(main,"inputs");using(var dialog=main.CreateTargetShortcutDialog())
            {
                dialog.Show();Application.DoEvents();Enter((HotkeyBox)inputs["DisplayMenuKey"],Keys.Alt|Keys.D2);
                if(settings.StartKey!="Alt+2"||settings.DisplayMenuKey!=""||((HotkeyBox)inputs["StartKey"]).Value!="Alt+2")throw new Exception("Main duplicate");
                for(int i=0;i<MainForm.TargetShortcutKeys.Length;i++)Enter((HotkeyBox)inputs[MainForm.TargetShortcutKeys[i]],Keys.Control|Keys.Alt|Keys.Shift|(Keys.F1+i));
                settings.Save();var loaded=new Settings(settings.ConfigPath);foreach(var key in MainForm.TargetShortcutKeys)if(Value(loaded,key)!=((HotkeyBox)inputs[key]).Value)throw new Exception("Saved INI "+key);
                Enter((HotkeyBox)inputs["CursorToggleKey"],Keys.Control|Keys.Alt|Keys.Shift|Keys.F1);
                if(settings.SelectAreaKey==""||settings.CursorToggleKey!=loaded.CursorToggleKey||new Settings(settings.ConfigPath).SelectAreaKey!=loaded.SelectAreaKey)throw new Exception("Popup duplicate");
                ((HotkeyBox)inputs["CursorToggleKey"]).ClearShortcut();settings.Save();if(settings.CursorToggleKey!=""||new Settings(settings.ConfigPath).CursorToggleKey!=""||Field<bool>(main,"capturingKey"))throw new Exception("Clear/capture");dialog.Close();
            }
            Call(main,"ReadSettings");settings.Save();if(new Settings(settings.ConfigPath).DisplayMenuKey!=settings.DisplayMenuKey)throw new Exception("Main save erased global");main.Close();
        });
        Check("Registration target ids / startup failures orange in popup / recovery clears orange / no actual system key registration",()=>
        {
            var settings=Config("registration");settings.AllowOverlappingHotkeys=false;foreach(var field in Settings.GlobalHotkeyFields)typeof(Settings).GetField(field)!.SetValue(settings,"");for(int i=0;i<MainForm.TargetShortcutKeys.Length;i++)typeof(Settings).GetField(MainForm.TargetShortcutKeys[i])!.SetValue(settings,"Ctrl+Alt+Shift+F"+(i+1));
            using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();var ids=new List<int>();int notices=0;main.HotkeyFailureNotice=_=>notices++;main.RegisterHotkey=(h,id,m,k)=>{ids.Add(id);return false;};Set(main,"preview",false);
            Call(main,"RegisterKeys");var inputs=Field<Dictionary<string,Control>>(main,"inputs");if(!ids.SequenceEqual(new[]{8,9,10,11,12,13,14,15,16,17,18,21,23,24,25,26,27,29,32,33,34})||notices!=1||MainForm.TargetShortcutKeys.Any(k=>inputs[k].BackColor.ToArgb()!=Color.FromArgb(255,158,62).ToArgb()))throw new Exception("Registration/startup display");
            using(var dialog=main.CreateTargetShortcutDialog()){dialog.Show();Application.DoEvents();if(MainForm.TargetShortcutKeys.Any(k=>inputs[k].BackColor.ToArgb()!=Color.FromArgb(255,158,62).ToArgb()))throw new Exception("Failure color lost");dialog.Close();}
            Call(main,"RegisterKeys");if(notices!=1)throw new Exception("Repeated startup error");main.RegisterHotkey=(h,id,m,k)=>true;Call(main,"RegisterKeys");if(MainForm.TargetShortcutKeys.Any(k=>inputs[k].BackColor.ToArgb()==Color.FromArgb(255,158,62).ToArgb()))throw new Exception("Recovered color");
            Field<List<int>>(main,"hotkeys").Clear();Set(main,"preview",true);main.Close();
        });
        Check("Global message dispatch matches local functions / opens monitor and window submenus / busy and dialog guards",()=>
        {
            var settings=Config("dispatch");using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();var menu=Field<ContextMenuStrip>(main,"targetMenu");var inputs=Field<Dictionary<string,Control>>(main,"inputs");
            void Send(int id){var message=Message.Create(main.Handle,0x312,(IntPtr)id,IntPtr.Zero);typeof(MainForm).GetMethod("WndProc",Flags)!.Invoke(main,new object[]{message});}
            void CheckMenu(int id,int index)
            {
                bool opened=false;
                ToolStripDropDownCloseReason? closed=null;
                void Opened(object? sender,EventArgs e)=>opened=true;
                void Closed(object? sender,ToolStripDropDownClosedEventArgs e)=>closed=e.CloseReason;
                menu.Opened+=Opened;
                menu.Closed+=Closed;
                try
                {
                    Send(id);
                    Application.DoEvents();
                    bool child=menu.Items.Count>index&&menu.Items[index] is ToolStripMenuItem item&&item.DropDown.Visible;
                    if(!menu.Visible||!child)
                        throw new Exception($"Global menu {id}, opened={opened}, visible={menu.Visible}, child={child}, closed={closed}, "+
                            $"foreground={WindowCapture.GetForegroundWindow()==main.Handle}, state={main.WindowState}, modifiers={Control.ModifierKeys}");
                }
                finally{menu.Opened-=Opened;menu.Closed-=Closed;menu.Close();}
            }
            CheckMenu(10,2);
            CheckMenu(11,3);
            Send(12);if(settings.CaptureTarget!="Audio"||settings.AudioCodec!="MP3")throw new Exception("Global MP3");Send(9);if(settings.CaptureTarget!="Rectangle")throw new Exception("Global rectangle");
            foreach(var pair in new[]{("SystemAudio",13),("Microphone",14),("Cursor",16)}){var box=(CheckBox)inputs[pair.Item1];bool old=box.Checked;Send(pair.Item2);if(box.Checked==old)throw new Exception("Global toggle "+pair.Item1);}
            var webcam=(CheckBox)inputs["Webcam"];bool previous=webcam.Checked;bool enabled=webcam.Enabled;Send(15);if(webcam.Checked!=(enabled?!previous:previous))throw new Exception("Global webcam guard");
            bool value=((CheckBox)inputs["SystemAudio"]).Checked;Set(main,"editingEncoderSettings",true);Send(13);Send(10);if(value!=((CheckBox)inputs["SystemAudio"]).Checked||menu.Visible)throw new Exception("Dialog dispatch guard");Set(main,"editingEncoderSettings",false);main.Close();
        });
        Check("Only window submenu returns to normal height / root and display heights stay doubled / centered renderer",()=>
        {
            using var main=new MainForm(Config("height"),preview:true);main.Show();main.BuildTargetMenu();var menu=Field<ContextMenuStrip>(main,"targetMenu");menu.Show(main,10,10);
            var windows=menu.Items.OfType<ToolStripMenuItem>().Single(i=>i.Tag is "Window");DialogLayoutTests.LoadTestWindows(main,windows,true);foreach(var item in windows.DropDownItems.OfType<ToolStripMenuItem>()){using var baseline=new ToolStripMenuItem(item.Text,item.Image){Font=item.Font};if(item.Height!=item.GetPreferredSize(Size.Empty).Height||!item.AutoSize)throw new Exception($"Window height {item.Height}, preferred {item.GetPreferredSize(Size.Empty).Height}, auto {item.AutoSize}");}
            var display=menu.Items.OfType<ToolStripMenuItem>().Single(i=>i.Tag is "Display");
            foreach(var item in menu.Items.OfType<ToolStripMenuItem>().Concat(display.DropDownItems.OfType<ToolStripMenuItem>()))
            {
                if(item is not TargetMenuItem {DoubleHeight:true} tall)throw new Exception("Target height flag");
                int height=tall.Height;
                tall.DoubleHeight=false;
                try{if(height!=2*tall.GetPreferredSize(Size.Empty).Height)throw new Exception("Target height "+height);}
                finally{tall.DoubleHeight=true;}
            }
            using(var image=new Bitmap(windows.DropDown.Width,windows.DropDown.Height)){windows.DropDown.DrawToBitmap(image,windows.DropDown.ClientRectangle);image.Save(Path.Combine(directory,"window-submenu-normal.png"));}menu.Close();main.Close();
        });
    }
}
