using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class LocalGlobalShortcutTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,Flags)!.GetValue(o)!;
    static void Set(object o,string name,object value)=>o.GetType().GetField(name,Flags)!.SetValue(o,value);
    static string Value(Settings settings,string key)=>(string)typeof(Settings).GetField(key)!.GetValue(settings)!;
    static void Call(object o,string method)=>o.GetType().GetMethod(method,Flags)!.Invoke(o,null);
    static IEnumerable<Control> All(Control root){foreach(Control child in root.Controls){yield return child;foreach(var c in All(child))yield return c;}}
    static void Enter(HotkeyBox box,Keys data){typeof(HotkeyBox).GetMethod("BeginCapture",Flags)!.Invoke(box,null);box.AcceptKey(data);}
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}finally{L.Load("ko-KR");}File.WriteAllText(Path.Combine(directory,"local-global-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name,string language="ko-KR")=>new(Path.Combine(directory,name+".ini")){Language=language,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",ActiveWindowScreenshotKey=""};
        Check("Local defaults F1-F6/F9-F12 / global defaults None / INI defaults and explicit values preserved",()=>
        {
            var settings=Config("defaults");string[] expected=["F1","F2","F3","","","F9","F10","F11","F12","F6","","F7","F8","","","","","F5","","","F4","",""];
            if(!MainForm.LocalTargetShortcutKeys.Select(k=>Value(settings,k)).SequenceEqual(expected)||MainForm.TargetShortcutKeys.Any(k=>Value(settings,k)!=""))throw new Exception("Defaults");
            settings.LocalSelectAreaKey="Ctrl+Shift+F12";settings.LocalRectangleAreaKey="";settings.SelectAreaKey="Ctrl+Alt+F11";settings.Save();var loaded=new Settings(settings.ConfigPath);
            if(loaded.LocalSelectAreaKey!=settings.LocalSelectAreaKey||loaded.LocalRectangleAreaKey!=""||loaded.LocalCursorToggleKey!="F12"||loaded.SelectAreaKey!=settings.SelectAreaKey)throw new Exception("Roundtrip");
        });
        Check("Explicit Hotkeys section preserves blank locals and assigned globals",()=>
        {
            string path=Path.Combine(directory,"legacy.ini");File.WriteAllText(path,"[Hotkeys]\nLocalSelectAreaKey=\nLocalSystemAudioToggleKey=\nSelectAreaKey=F1\nStartKey=F6\nCaptureCopyKey=F9\n");var settings=new Settings(path);
            if(settings.SelectAreaKey!="F1"||settings.StartKey!="F6"||settings.CaptureCopyKey!="F9"||settings.LocalSelectAreaKey!=""||settings.LocalSystemAudioToggleKey!=""||settings.LocalCursorToggleKey!="F12"||settings.LocalRectangleAreaKey!="F2")throw new Exception("Existing keys displaced");
            settings.LocalSelectAreaKey="Ctrl+F12";settings.Save();if(new Settings(path).LocalSelectAreaKey!="Ctrl+F12")throw new Exception("Explicit local overwritten");
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": wide two-column dialog / bold headings / English label width / no scope or F suffixes / reopen",()=>
        {
            using var main=new MainForm(Config("layout-"+code,code),preview:true);main.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(main,"inputs");
            if(Field<Button>(main,"targetShortcutButton").Text.Contains("(전역)")||Field<Button>(main,"targetShortcutButton").Text.Contains("(global)"))throw new Exception("Button scope suffix remains");
            for(int open=0;open<2;open++)
            {
                using var dialog=main.CreateTargetShortcutDialog();dialog.Show();Application.DoEvents();if(dialog.Width<=720||dialog.Text.Contains("(전역)")||dialog.Text.Contains("(global)"))throw new Exception("Dialog title/width");
                var headers=All(dialog).OfType<Label>().Where(l=>l.Font.Bold).ToArray();if(headers.Length!=2||headers[0].Text!=L.T("targetKeys.localHeader")||headers[1].Text!=L.T("targetKeys.globalHeader"))throw new Exception("Bold headings");
                if(headers.Any(h=>TextRenderer.MeasureText(h.Text,h.Font,new Size(h.Width,0),TextFormatFlags.WordBreak).Height>h.Height))throw new Exception("Header clipped");
                int? xLocal=null,xGlobal=null;for(int i=0;i<MainForm.LocalTargetShortcutKeys.Length;i++)
                {
                    var left=(HotkeyBox)inputs[MainForm.LocalTargetShortcutKeys[i]];var right=(HotkeyBox)inputs[MainForm.TargetShortcutKeys[i]];
                    foreach(var box in new[]{left,right})
                    {
                        if(box.FindForm()!=dialog||box.IsDisposed)throw new Exception("Missing borrowed box");var row=box.Parent!;var label=row.Controls.OfType<Label>().Single();var clear=row.Controls.OfType<Button>().Single();
                        if(label.Text.Contains("(F")||label.Text.Contains("(전역)")||label.Text.Contains("(global)"))throw new Exception("Caption suffix remains");
                        if(label.Right>box.Left||box.Left-label.Right>6||box.Right>clear.Left||clear.Right>row.Width||TextRenderer.MeasureText(label.Text,label.Font,new Size(label.Width,0),TextFormatFlags.WordBreak).Height>label.Height)throw new Exception("Caption or control overlap");
                    }
                    var lp=dialog.PointToClient(left.PointToScreen(Point.Empty));var rp=dialog.PointToClient(right.PointToScreen(Point.Empty));xLocal??=lp.X;xGlobal??=rp.X;
                    if(lp.X!=xLocal||rp.X!=xGlobal||lp.Y!=rp.Y||left.RectangleToScreen(left.ClientRectangle).Right>=right.RectangleToScreen(right.ClientRectangle).Left)throw new Exception("Column alignment");
                }
                if(All(dialog).OfType<HotkeyBox>().Count()!=MainForm.TargetShortcutKeys.Length+MainForm.LocalTargetShortcutKeys.Length||All(dialog).OfType<Button>().Any(b=>b.Text=="?"))throw new Exception("Count/help");
                var close=All(dialog).OfType<Button>().Single(b=>b.DialogResult==DialogResult.OK);
                var last=(HotkeyBox)inputs["LocalFpsDisplayKey"];
                foreach(string prefix in new[]{"Local",""})
                {
                    var first=inputs[prefix+"NoRecordingKey"].Parent!;
                    var second=inputs[prefix+"SelectAreaKey"].Parent!;
                    if(first.Parent!=second.Parent||first.Parent!.Controls.GetChildIndex(first)!=1||first.Parent.Controls.GetChildIndex(second)!=2)throw new Exception("No recording row order");
                }
                var scroll=All(dialog).OfType<FlowLayoutPanel>().Single(c=>c.AutoScroll);scroll.AutoScrollPosition=new Point(0,scroll.VerticalScroll.Maximum);
                Application.DoEvents();
                int gap=close.PointToScreen(Point.Empty).Y-last.Parent!.RectangleToScreen(last.Parent.ClientRectangle).Bottom;
                if(close.Height<TextRenderer.MeasureText(close.Text,close.Font).Height+10||gap<0||gap>20)throw new Exception("Close text clipped or excess gap");
                if(open==0){using var image=new Bitmap(dialog.Width,dialog.Height);dialog.DrawToBitmap(image,new Rectangle(Point.Empty,dialog.Size));image.Save(Path.Combine(directory,code+"-local-global.png"));}
                dialog.Close();
            }
            foreach(string key in MainForm.TargetShortcutKeys.Concat(MainForm.LocalTargetShortcutKeys))if(inputs[key].IsDisposed||inputs[key].Parent!=null)throw new Exception("Controls disposed on close");
            Field<ComboBox>(main,"languageSelector").SelectedIndex=code=="ko-KR"?1:0;Application.DoEvents();using(var dialog=main.CreateTargetShortcutDialog()){if(dialog.Text!=L.T("targetKeys.button"))throw new Exception("Language switch");}main.Close();
        });
        Check("Local edits preserve existing assignments and save explicitly / locked INI retry",()=>
        {
            var settings=Config("edit");settings.StartKey="Alt+2";using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(main,"inputs");string notice="";main.ShortcutNotice=text=>notice=text;
            using(var dialog=main.CreateTargetShortcutDialog())
            {
                dialog.Show();Application.DoEvents();Enter((HotkeyBox)inputs["LocalSystemAudioToggleKey"],Keys.Alt|Keys.D2);
                if(settings.StartKey!="Alt+2"||settings.LocalSystemAudioToggleKey!="F9")throw new Exception("Local to global duplicate");
                Enter((HotkeyBox)inputs["SystemAudioToggleKey"],Keys.F9);
                if(settings.LocalSystemAudioToggleKey!="F9"||settings.SystemAudioToggleKey!="")throw new Exception("Global to local duplicate");
                Enter((HotkeyBox)inputs["LocalMicrophoneToggleKey"],Keys.F12);
                if(settings.LocalCursorToggleKey!="F12"||settings.LocalMicrophoneToggleKey!="F10"||Field<bool>(main,"capturingKey"))throw new Exception("Local duplicate");
                settings.Save();
                ((HotkeyBox)inputs["LocalMicrophoneToggleKey"]).ClearShortcut();dialog.Close();
            }
            if(new Settings(settings.ConfigPath).LocalMicrophoneToggleKey!="F10")throw new Exception("Early write");
            using(var locked=new FileStream(settings.ConfigPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            {
                bool failed=false;try{settings.Save();}catch(Exception e)when(e is IOException or UnauthorizedAccessException){failed=true;}
                if(!failed||settings.LocalMicrophoneToggleKey!="")throw new Exception("Locked save");
            }
            settings.Save();if(new Settings(settings.ConfigPath).LocalMicrophoneToggleKey!="")throw new Exception("Clear");
            main.Close();
        });
        Check("Focus restored during completion does not restart capture in local, global or main shortcut fields",()=>
        {
            var settings=Config("focus-return");using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(main,"inputs");
            main.ShortcutNotice=_=>{};
            using var dialog=main.CreateTargetShortcutDialog();dialog.Show();Application.DoEvents();
            foreach(string key in new[]{"LocalSelectAreaKey","SelectAreaKey","StartKey"})
            {
                var box=(HotkeyBox)inputs[key];
                // Windows can raise Enter when a modal notice restores the owner's input focus.
                void Restore(bool active){if(!active)typeof(HotkeyBox).GetMethod("OnEnter",Flags)!.Invoke(box,new object[]{EventArgs.Empty});}
                box.CaptureChanged+=Restore;
                try
                {
                    Enter(box,Keys.Control|Keys.F22);Application.DoEvents();settings.Save();
                    if(Field<bool>(box,"capturing")||Field<bool>(main,"capturingKey")||box.Value!="Ctrl+F22"||box.Text!="Ctrl+F22"||new Settings(settings.ConfigPath).GetType().GetField(key)!.GetValue(new Settings(settings.ConfigPath)) as string!="Ctrl+F22")throw new Exception("Focus return restarted capture or lost assignment: "+key);
                }
                finally{box.CaptureChanged-=Restore;}
                Enter(box,Keys.Control|Keys.F12);if(box.Value!="Ctrl+F12"||Field<bool>(box,"capturing"))throw new Exception("Next deliberate edit blocked");box.ClearShortcut();
            }
            dialog.Close();main.Close();
        });
        Check("Custom Ctrl/Alt local dispatch / old F9 no longer works / repeat suppression / PrintScreen release / dialog guard",()=>
        {
            using var main=new MainForm(Config("dispatch"),preview:true);main.Show();Application.DoEvents();main.ShortcutNotice=_=>{};var inputs=Field<Dictionary<string,Control>>(main,"inputs");var system=(CheckBox)inputs["SystemAudio"];bool old=system.Checked;
            main.CommitShortcut("LocalSystemAudioToggleKey","Ctrl+Alt+F12");if(main.HandleFunctionKey(Keys.F9)||system.Checked!=old)throw new Exception("Old fixed F9 remains");
            Keys key=Keys.Control|Keys.Alt|Keys.F12;if(!main.HandleLocalKeyMessage(0x104,key,false)||system.Checked==old)throw new Exception("Alt command not dispatched");main.HandleLocalKeyMessage(0x104,key,true);if(system.Checked==old)throw new Exception("Autorepeat toggled twice");
            main.CommitShortcut("LocalSystemAudioToggleKey","PrintScreen");bool state=system.Checked;main.HandleLocalKeyMessage(0x101,Keys.PrintScreen,false);if(system.Checked==state)throw new Exception("Release-only PrintScreen");state=system.Checked;main.HandleLocalKeyMessage(0x100,Keys.PrintScreen,false);main.HandleLocalKeyMessage(0x101,Keys.PrintScreen,false);if(system.Checked==state)throw new Exception("PrintScreen double dispatch");
            Set(main,"editingEncoderSettings",true);state=system.Checked;if(main.HandleFunctionKey(Keys.PrintScreen)||system.Checked!=state)throw new Exception("Dialog intercepted");Set(main,"editingEncoderSettings",false);Set(main,"capturingKey",true);if(main.HandleFunctionKey(Keys.PrintScreen))throw new Exception("Key entry intercepted");Set(main,"capturingKey",false);main.Close();
        });
        Check("Global dispatch independent of local key / updated menu and source hints / no global registration of local defaults",()=>
        {
            var settings=Config("global");settings.AllowOverlappingHotkeys=false;foreach(var field in Settings.GlobalHotkeyFields)typeof(Settings).GetField(field)!.SetValue(settings,"");using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();main.ShortcutNotice=_=>{};var inputs=Field<Dictionary<string,Control>>(main,"inputs");
            main.CommitShortcut("SystemAudioToggleKey","F9");if(settings.LocalSystemAudioToggleKey!="F9"||settings.SystemAudioToggleKey!="")throw new Exception("Existing local changed");main.CommitShortcut("LocalSystemAudioToggleKey","");main.CommitShortcut("SystemAudioToggleKey","F9");var system=(CheckBox)inputs["SystemAudio"];bool before=system.Checked;if(main.HandleFunctionKey(Keys.F9))throw new Exception("Cleared local executed");
            var message=Message.Create(main.Handle,0x312,(IntPtr)13,IntPtr.Zero);typeof(MainForm).GetMethod("WndProc",Flags)!.Invoke(main,new object[]{message});if(system.Checked==before)throw new Exception("Global action tied to local binding");
            main.CommitShortcut("LocalDisplayMenuKey","Ctrl+F12");main.BuildTargetMenu();if(!Field<ContextMenuStrip>(main,"targetMenu").Items.OfType<ToolStripMenuItem>().Single(i=>i.Tag is "Display").Text!.Contains("Ctrl+F12")||Field<ContextMenuStrip>(main,"targetMenu").Items.OfType<ToolStripMenuItem>().Single(i=>i.Tag is "Display").Text!.Contains("(F3)"))throw new Exception("Stale menu label");
            main.CommitShortcut("LocalMicrophoneToggleKey","Alt+F11");if(!((SourceToggle)inputs["Microphone"]).HintText.Contains("Alt+F11")||((SourceToggle)inputs["Microphone"]).HintText.Contains("(F10)"))throw new Exception("Stale source hint");
            var ids=new List<int>();main.RegisterHotkey=(h,id,m,k)=>{ids.Add(id);return false;};main.HotkeyFailureNotice=_=>{};Set(main,"preview",false);Call(main,"RegisterKeys");if(!ids.SequenceEqual(new[]{13}))throw new Exception("Local keys registered globally");Set(main,"preview",true);main.Close();
        });
    }
}
