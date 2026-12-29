using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class HotkeyNoticeTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    [DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr window,IntPtr dc);
    [DllImport("gdi32.dll")]static extern int GetPixel(IntPtr dc,int x,int y);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,int message,IntPtr w,IntPtr l);
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,Flags)!.GetValue(o)!;
    static void Set(object o,string name,object value)=>o.GetType().GetField(name,Flags)!.SetValue(o,value);
    static void Call(object o,string name)=>o.GetType().GetMethod(name,Flags)!.Invoke(o,null);
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);
        string? currentCase=null;
        var uiErrors=new List<string>();
        var errorPath=Path.Combine(directory,"hotkey-notice-ui-errors.jsonl");
        File.WriteAllText(errorPath,"");
        void OnThreadException(object sender,ThreadExceptionEventArgs e)
        {
            var form=Form.ActiveForm;
            Control? focused=form?.ActiveControl;
            while(focused is ContainerControl container&&container.ActiveControl is { } child)focused=child;
            var entry=JsonSerializer.Serialize(new
            {
                time=DateTimeOffset.Now,test=currentCase,window=form?.Text,windowType=form?.GetType().Name,
                activeControl=focused?.Name,activeControlType=focused?.GetType().Name,error=e.Exception.ToString()
            });
            uiErrors.Add(e.Exception.ToString());
            File.AppendAllText(errorPath,entry+Environment.NewLine);
        }
        Application.ThreadException+=OnThreadException;
        try{RunCases(directory,uiErrors,name=>currentCase=name);}
        finally{Application.ThreadException-=OnThreadException;}
        if(uiErrors.Count>0)Environment.ExitCode=1;
    }
    static void RunCases(string directory,List<string> uiErrors,Action<string?> setCase)
    {
        var results=new List<object>();
        static void Pump(int milliseconds)
        {
            long until=Environment.TickCount64+milliseconds;
            do{Application.DoEvents();Thread.Sleep(5);}while(Environment.TickCount64<until);
        }
        void Check(string name,Action action)
        {
            setCase(name);
            int firstError=uiErrors.Count;
            string? error=null;
            try{action();}
            catch(Exception e){error=e.ToString();}
            finally{L.Load("ko-KR");setCase(null);}
            var threadErrors=uiErrors.Skip(firstError).ToArray();
            results.Add(new{name,passed=error is null&&threadErrors.Length==0,error,threadErrors});
            File.WriteAllText(Path.Combine(directory,"hotkey-notice-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        }
        Settings Config(string name){var value=new Settings(Path.Combine(directory,name+".ini")){AllowOverlappingHotkeys=false,PassGlobalHotkeys=false,ToolsFolder=Path.GetFullPath("outputs/FreedomSnapRec/tools")};foreach(string key in Settings.GlobalHotkeyFields)typeof(Settings).GetField(key)!.SetValue(value,"");return value;}
        Check("Only assigned shortcut values are bold through capture, clear and parent font changes",()=>{
            using var regular=new Font(SystemFonts.MessageBoxFont!.FontFamily,12,FontStyle.Regular);
            using var changed=new Font(regular.FontFamily,14,FontStyle.Italic);
            using var parent=new Panel{Font=regular};
            using var box=new HotkeyBox("Alt+1");
            parent.Controls.Add(box);
            void Verify(string text,bool bold)
            {
                if(box.Text!=text||box.Font.Bold!=bold||box.Font.Size!=parent.Font.Size||box.Font.Italic!=parent.Font.Italic)
                    throw new Exception($"Wrong shortcut display: {box.Text}, {box.Font}");
            }
            Verify("Alt+1",true);
            Call(box,"BeginCapture");Verify(L.T("ui.113"),false);
            box.AcceptKey(Keys.Escape);Verify("Alt+1",true);
            parent.Font=changed;Verify("Alt+1",true);
            box.ClearShortcut();Verify(L.T("ui.114"),false);
            box.AssignEscape();Verify("Escape",true);
            box.RefreshLanguage();Verify("Escape",true);
        });
        Check("Clipped shortcut values expose the full combination as a tooltip",()=>{
            const string shortcut="Ctrl+Alt+Shift+PageDown";
            using var box=new HotkeyBox(shortcut){Width=120};
            var hint=Field<ToolTip>(box,"overflowHint");
            if(hint.GetToolTip(box)!=shortcut)throw new Exception("Clipped combination is missing its tooltip");
            box.Width=400;
            if(hint.GetToolTip(box)!="")throw new Exception("Visible combination retained its tooltip");
            box.Width=120;box.ClearShortcut();
            if(hint.GetToolTip(box)!="")throw new Exception("Cleared combination retained its tooltip");
        });
        Check("Long shortcuts expand the main input only and restore its original width when cleared",()=>{
            using var main=new MainForm(Config("shortcut-width"),preview:true);
            var boxes=Field<Dictionary<string,Control>>(main,"inputs");
            var windowSize=main.Size;
            foreach(var (key,value) in new[]{("CompactKey","Ctrl+Alt+Shift+F12"),("StartKey","Ctrl+Alt+Shift+PageDown")})
            {
                var box=(HotkeyBox)boxes[key];
                int original=box.Width;
                box.SetShortcut(value);
                int textWidth=TextRenderer.MeasureText(value,box.Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix).Width;
                if(box.Width<=original||box.ClientSize.Width<textWidth||main.Size!=windowSize)throw new Exception($"Incorrect width for {key}");
                box.SetShortcut("");
                if(box.Width!=original||main.Size!=windowSize)throw new Exception($"Could not restore width for {key}");
            }
        });
        Check("Aggregated startup notice / exact orange background / normal text / suppress repeats / success and clear restore",()=>
        {
            var settings=Config("aggregate");settings.StartKey="Ctrl+Alt+Shift+F19";settings.SelectAreaKey="Ctrl+Alt+Shift+F20";
            using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(main,"inputs");var first=(HotkeyBox)inputs["StartKey"];var second=(HotkeyBox)inputs["SelectAreaKey"];var normal=ThemeControlStyling.Theme(first).ControlColors.InputBackground;var secondNormal=ThemeControlStyling.Theme(second).ControlColors.InputBackground;
            int notices=0;string last="";main.HotkeyFailureNotice=text=>{notices++;last=text;};main.RegisterHotkey=(h,id,m,k)=>false;Set(main,"preview",false);Call(main,"RegisterKeys");
            if(notices!=1||!last.Contains("F19")||!last.Contains("F20")||first.BackColor.ToArgb()!=Color.FromArgb(255,158,62).ToArgb()||second.BackColor.ToArgb()!=first.BackColor.ToArgb()||first.ForeColor.ToArgb()!=ThemeControlStyling.Theme(first).ControlColors.InputText.ToArgb())throw new Exception("Startup aggregation/color");
            var lines=last[L.T("hotkeys.registrationFailure").Length..].ReplaceLineEndings("\n").Split('\n');if(lines.Length!=2||lines.Any(line=>!line.StartsWith("- ")))throw new Exception("Missing list prefixes");
            Call(main,"RegisterKeys");if(notices!=1)throw new Exception("Repeated startup notice");main.CommitShortcut("StartKey","Ctrl+Alt+Shift+F21");Call(main,"RegisterKeys");if(notices!=2||!last.Contains("F21")||last.Contains("F20"))throw new Exception("New-key notice");
            main.RegisterHotkey=(h,id,m,k)=>true;Call(main,"RegisterKeys");if(first.BackColor.ToArgb()!=normal.ToArgb()||second.BackColor.ToArgb()!=secondNormal.ToArgb())throw new Exception($"Success did not restore: expected={normal} ({normal.ToArgb():X8}), first={first.BackColor} ({first.BackColor.ToArgb():X8}), second={second.BackColor} ({second.BackColor.ToArgb():X8})");Field<List<int>>(main,"hotkeys").Clear();main.RegisterHotkey=(h,id,m,k)=>false;Call(main,"RegisterKeys");main.CommitShortcut("StartKey","");Call(main,"RegisterKeys");if(first.BackColor.ToArgb()!=normal.ToArgb())throw new Exception("Clear did not restore");Set(main,"preview",true);main.Close();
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
        Check("Warning placement follows main window, including reused notifications",()=>{
            using var main=new MainForm(Config("warning-position"),preview:true);
            main.StartPosition=FormStartPosition.Manual;
            var screens=Screen.AllScreens;
            var first=screens[0].WorkingArea;
            main.Location=new Point(first.Left+15,first.Top+15);main.Show();Pump(30);
            var log=main.ShowNotification("Warning","First");
            if(!Screen.FromRectangle(main.Bounds).WorkingArea.Contains(log.Bounds))throw new Exception("Initial warning outside owner monitor");
            var other=screens.Last().WorkingArea;
            main.Location=new Point(other.Right-Math.Min(main.Width,other.Width),other.Top+60);
            if(!ReferenceEquals(log,main.ShowNotification("Warning","Second"))||
                !Screen.FromRectangle(main.Bounds).WorkingArea.Contains(log.Bounds))
                throw new Exception("Reused warning outside owner monitor");
            var area=new Rectangle(-1280,20,1280,700);
            if(WindowPlacement.WarningBounds(new Rectangle(-100,300,300,200),new Size(1600,800),area)!=area)
                throw new Exception("Oversized warning at negative monitor coordinates");
            log.Close();main.Close();
        });
        Check("Shift+Tab respects chained controls and normal reverse order",()=>{
            using var form=new Form();
            var first=new TextBox{TabIndex=0};
            var second=new NumericUpDown{TabIndex=1};
            var third=new Button{TabIndex=2,Text="Third"};
            var shortcut=new HotkeyBox(""){TabIndex=3};
            form.Controls.AddRange([first,second,third,shortcut]);
            NumericInputBehavior.Chain(first,second);
            form.Show();form.Activate();Pump(40);
            form.ActiveControl=second;
            if(!NumericInputBehavior.MoveBack(second.Handle)||form.ActiveControl!=first)throw new Exception("Chained reverse navigation");
            form.ActiveControl=third;
            if(!NumericInputBehavior.MoveBack(third.Handle)||form.ActiveControl!=second)throw new Exception("Native reverse navigation");
            shortcut.Select();
            if(shortcut.IsCapturing||!NumericInputBehavior.MoveBack(shortcut.Handle)||form.ActiveControl!=third)
                throw new Exception("Tab focus alone entered shortcut capture");
            shortcut.Select();
            var activate=Message.Create(shortcut.Handle,0x100,(IntPtr)Keys.Space,IntPtr.Zero);
            typeof(HotkeyBox).GetMethod("ProcessCmdKey",Flags)!.Invoke(shortcut,new object[]{activate,Keys.Space});
            if(!shortcut.IsCapturing||NumericInputBehavior.MoveBack(shortcut.Handle))throw new Exception("Active shortcut entry was intercepted");
            shortcut.StopCapture();form.Close();
        });
        Check("Theme editor persists help color; native help and warning surfaces match",()=>{
            var original=ThemeControlStyling.Current;
            var background=Color.FromArgb(45,50,56);
            var colors=ThemeControlColors.Read(key=>key=="HelpBackground"?"#2D3238":null);
            if(colors.HelpBackground!=background||ThemeControlColors.Read(_=>null).HelpBackground!=SystemColors.Control)
                throw new Exception("Missing theme color or old theme fallback");
            var theme=original with{ControlColors=colors};
            using var editor=new ThemeButtonEditor(theme);
            if(!NumericInputBehavior.Descendants(editor).OfType<AreaColorSwatch>().Any(s=>s.AccessibleName==L.T("theme.controlColor.HelpBackground")&&s.Value==background))
                throw new Exception("Theme editor color missing");
            string folder=Path.Combine(directory,"theme");
            Directory.CreateDirectory(folder);
            ThemeFiles.SaveButtonColors("test.ini",theme.StartMinimizedButton,folder,controlColors:colors);
            if(!File.ReadAllText(Path.Combine(folder,"test.ini")).Contains("HelpBackground=#2D3238"))
                throw new Exception("Theme color did not persist");
            try
            {
                ThemeControlStyling.SetCurrent(theme);
                using var help=HelpService.CreateHelpDialog("Help test","Body");
                using var warning=new NotificationForm();
                warning.SetMessage("Warning test","Body");
                void CheckScreen(Form form,TextBoxBase body)
                {
                    form.TopMost=true;form.StartPosition=FormStartPosition.CenterScreen;form.Show();Pump(150);
                    var dc=GetDC(body.Handle);
                    if(dc==IntPtr.Zero)throw new Exception("Cannot access native text surface");
                    try
                    {
                        int pixel=GetPixel(dc,30,body.Height-30);
                        if(pixel!=ColorTranslator.ToWin32(background)||body.ForeColor.ToArgb()!=Color.White.ToArgb())
                            throw new Exception($"Native {form.Text} colors: {pixel:X8}/{body.ForeColor.ToArgb():X8}");
                    }
                    finally{ReleaseDC(body.Handle,dc);}
                    form.Hide();
                }
                CheckScreen(help,help.Controls.OfType<RichTextBox>().Single());
                CheckScreen(warning,warning.Details);
            }
            finally{ThemeControlStyling.SetCurrent(original);}
        });
        Check("Drawing clear cannot share an assigned shortcut in either direction",()=>{
            var settings=Config("drawing-conflict");settings.StartKey="Alt+1";settings.DrawingClearKey="Ctrl+Delete";settings.SelectAreaKey="F1";
            using var main=new MainForm(settings,preview:true);main.Show();Pump(30);
            main.CommitShortcut("StartKey","Ctrl+Delete");Call(main,"ShowShortcutNotice");
            var warning=Field<NotificationForm>(main,"recordingWarningWindow");
            if(settings.StartKey!="Alt+1"||settings.DrawingClearKey!="Ctrl+Delete"||!warning.Details.Text.Contains(L.T("draw.clearKey")))
                throw new Exception("Recording overwrote clear binding");
            main.CommitDrawingClearShortcut("Alt+1");Call(main,"ShowShortcutNotice");
            if(settings.StartKey!="Alt+1"||settings.DrawingClearKey!="Ctrl+Delete"||!warning.Details.Text.Contains(L.T("ui.055")))
                throw new Exception("Clear overwrote recording binding");
            main.CommitDrawingClearShortcut("F1");Call(main,"ShowShortcutNotice");
            warning.Close();Pump(180);
            if(Field<Form>(main,"shortcutDialog") is not {Visible:true} target)throw new Exception("Existing shortcut not revealed after close");
            target.Close();main.Close();
        });
        Check("Legacy drawing clear collision keeps saved keys and disables destructive dispatch",()=>{
            var settings=Config("legacy-drawing-conflict");settings.StartKey=settings.DrawingClearKey="Ctrl+Delete";
            using var main=new MainForm(settings,preview:true);
            if(main.DrawingClearShortcut!=""||settings.StartKey!="Ctrl+Delete"||settings.DrawingClearKey!="Ctrl+Delete")
                throw new Exception("Legacy drawing collision is active or was overwritten");
            main.CommitShortcut("StartKey","Alt+1");
            if(main.DrawingClearShortcut!="Ctrl+Delete")throw new Exception("Drawing clear was not restored after resolving collision");
        });
        Check("Settings apply preview key moves in both directions, swaps and reject final collisions",()=>{
            foreach(int mode in new[]{0,1,2,3,4})
            {
                var s=Config("draft-"+mode);s.WebcamPreviewKey="Ctrl+Tab";s.MousePreviewKey="Shift+Tab";s.StartKey="Alt+1";
                using var dialog=new EncoderSettingsForm(s);dialog.Show();Pump(40);
                string webcam=mode switch{0=>"Shift+Tab",1=>"Ctrl+F19",2=>"Shift+Tab",3=>"Alt+1",_=>"Ctrl+Delete"};
                string mouse=mode switch{0=>"Ctrl+F19",1=>"Ctrl+Tab",2=>"Ctrl+Tab",3=>"Ctrl+F19",_=>"Shift+Tab"};
                dialog.WebcamPreviewKey.SetShortcut(webcam);dialog.MousePreviewKey.SetShortcut(mouse);
                if(mode==4)dialog.DrawingClearKeyBox.SetShortcut("Ctrl+F18");
                dialog.SaveValues();
                if(dialog.DialogResult!=DialogResult.OK||s.MousePreviewKey!=mouse||
                    s.WebcamPreviewKey!=(mode==3?"Ctrl+Tab":webcam)||s.StartKey!="Alt+1"||
                    (mode==3?!dialog.RejectedShortcutConflicts.Contains("StartKey"):dialog.RejectedShortcutConflicts.Length!=0))
                    throw new Exception($"Final-draft mismatch: {mode} ({s.WebcamPreviewKey}/{s.MousePreviewKey})");
                if(mode==4&&s.DrawingClearKey!="Ctrl+F18")throw new Exception("Drawing clear key move rejected");
            }
        });
        Check("Settings merges only edited shortcut controls and distinguishes new draft conflicts",()=>{
            var s=Config("concurrent-shortcuts");
            s.WebcamPreviewKey="Ctrl+Tab";s.MousePreviewKey="Shift+Tab";
            using(var dialog=new EncoderSettingsForm(s))
            {
                dialog.Show();Pump(40);
                s.WebcamPreviewKey="Ctrl+F19";s.MousePreviewKey="Ctrl+F18";
                dialog.TextEditor.LoadOptions(new TextOverlayOptions("Updated"));
                dialog.SaveValues();
                if(s.WebcamPreviewKey!="Ctrl+F19"||s.MousePreviewKey!="Ctrl+F18"||s.TextOverlay.Text!="Updated")
                    throw new Exception("A stale shortcut overwrote a newer assignment");
            }
            using(var dialog=new EncoderSettingsForm(s))
            {
                dialog.Show();Pump(40);
                dialog.WebcamPreviewKey.SetShortcut("Alt+F16");dialog.DrawingClearKeyBox.SetShortcut("Alt+F16");
                dialog.SaveValues();
                if(s.WebcamPreviewKey!="Ctrl+F19"||s.MousePreviewKey!="Ctrl+F18"||
                    dialog.RejectedShortcutConflicts.Length!=0||
                    !dialog.RejectedDraftShortcutConflicts.ToHashSet().SetEquals(new[]{"WebcamPreviewKey","DrawingClearKey"}))
                    throw new Exception("Duplicate drafts were treated as existing assignments");
            }
        });
        Check("The preview shortcuts can share one binding while unrelated shortcuts still conflict",()=>
        {
            var defaults=new Settings(Path.Combine(directory,"shared-defaults.ini"));
            if(defaults.WebcamPreviewKey!=""||defaults.MousePreviewKey!="")throw new Exception("Shared defaults");
            var settings=Config("shared-preview");settings.WebcamPreviewKey="Ctrl+Tab";
            using var main=new MainForm(settings,preview:true);
            main.Show();Pump(40);
            main.CommitShortcut("MousePreviewKey","Ctrl+Tab");
            if(settings.MousePreviewKey!="Ctrl+Tab")throw new Exception("Main rejected the shared key");
            main.CommitShortcut("StartKey","Ctrl+Tab");
            if(settings.StartKey=="Ctrl+Tab")throw new Exception("Recording collided with the shared key");
            using(var dialog=new EncoderSettingsForm(settings))
            {
                dialog.Show();Pump(40);
                dialog.WebcamPreviewKey.SetShortcut("Ctrl+F19");dialog.MousePreviewKey.SetShortcut("Ctrl+F19");
                dialog.SaveValues();
                if(dialog.DialogResult!=DialogResult.OK||settings.WebcamPreviewKey!="Ctrl+F19"||settings.MousePreviewKey!="Ctrl+F19"||
                   dialog.RejectedShortcutConflicts.Length!=0||dialog.RejectedDraftShortcutConflicts.Length!=0)
                    throw new Exception("Settings rejected the shared key");
            }
            var registrations=new List<int>();
            settings.AllowOverlappingHotkeys=false;
            main.RegisterHotkey=(_,id,_,key)=>{if(key==(uint)Keys.F19)registrations.Add(id);return true;};
            Set(main,"preview",false);
            try
            {
                Call(main,"RegisterKeys");
                if(registrations.Count!=1)throw new Exception("Shared key must register once");
                bool mouse=settings.MouseShowEffects,webcam=settings.WebcamShowPreview;
                var message=Message.Create(main.Handle,0x312,(IntPtr)registrations[0],IntPtr.Zero);
                typeof(MainForm).GetMethod("WndProc",Flags)!.Invoke(main,new object[]{message});
                if(settings.MouseShowEffects==mouse||settings.WebcamShowPreview==webcam||
                   settings.TextOverlayShowPreview!=settings.WebcamShowPreview)throw new Exception("Shared binding did not toggle both displays");
            }
            finally{Set(main,"preview",true);main.Close();}
        });
        Check("Undo and redo retain priority over legacy drawing-clear assignments",()=>{
            foreach(string reserved in new[]{"Ctrl+Z","Ctrl+Shift+Z"})
            {
                var settings=Config("legacy-"+reserved);settings.DrawingClearKey=reserved;
                using var main=new MainForm(settings,preview:true);
                if(main.DrawingClearShortcut!=""||settings.DrawingClearKey!=reserved)
                    throw new Exception($"Reserved drawing shortcut was enabled or overwritten: {reserved}");
                using var dialog=new EncoderSettingsForm(settings);
                dialog.Show();Pump(40);dialog.SaveValues();
                if(dialog.DialogResult!=DialogResult.OK||settings.DrawingClearKey!=reserved)
                    throw new Exception($"Unedited legacy key blocked a settings save: {reserved}");
            }
        });
        Check("Replacing a duplicate warning cancels its deferred highlight",()=>{
            var settings=Config("obsolete");settings.SelectAreaKey="F1";
            using var main=new MainForm(settings,preview:true);main.Show();Pump(30);
            main.CommitShortcut("StartKey","F1");Call(main,"ShowShortcutNotice");
            var warning=Field<NotificationForm>(main,"recordingWarningWindow");
            if(!ReferenceEquals(warning,main.ShowNotification("Done","Task completed")))throw new Exception("Alert did not reuse window");
            warning.Close();Pump(140);
            if(Field<Form>(main,"shortcutDialog") is {Visible:true})throw new Exception("Previous callback survived");
            main.Close();
        });
        Check("Duplicate-rejected notice uses shared log; ordinary text still closes with Space",()=>{
            using var main=new MainForm(Config("duplicate"),preview:true);main.Show();Application.DoEvents();main.CommitShortcut("StartKey","Alt+2");main.CommitShortcut("SelectAreaKey","Alt+2");
            var configuration=Field<Settings>(main,"settings");
            if(configuration.StartKey!="Alt+2"||configuration.SelectAreaKey=="Alt+2")throw new Exception("Duplicate modified the bindings");
            Call(main,"ShowShortcutNotice");
            var input=(HotkeyBox)Field<Dictionary<string,Control>>(main,"inputs")["StartKey"];
            var initial=input.BackColor;
            var log=Field<NotificationForm>(main,"recordingWarningWindow");
            using var help=HelpService.CreateHelpDialog("Help","Body");
            if(log.Modal||!main.Enabled||log.Details.BackColor.ToArgb()!=SystemColors.Control.ToArgb()||
                log.Details.BackColor.ToArgb()!=help.Controls.OfType<RichTextBox>().Single().BackColor.ToArgb())throw new Exception("Duplicate notice modality or background");
            using(var bitmap=new Bitmap(log.Details.Width,log.Details.Height))
            {
                log.Details.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
                if(bitmap.GetPixel(20,bitmap.Height-20).ToArgb()!=SystemColors.Control.ToArgb())throw new Exception("Notification rendered the wrong background");
            }
            Pump(850);
            if(input.BackColor.ToArgb()!=initial.ToArgb())throw new Exception("Highlight started before close");
            var colors=new List<int>();
            input.BackColorChanged+=(_,_)=>colors.Add(input.BackColor.ToArgb());
            log.Close();Pump(1060);
            int on=SystemColors.Info.ToArgb(),off=initial.ToArgb();
            if(!colors.SequenceEqual(new[]{on,off,on,off}))
                throw new Exception($"Wrong flash colors after close. Expected {on:X8}/{off:X8}, saw {string.Join(", ",colors.Select(c=>c.ToString("X8")))}.");
            if(input.BackColor.ToArgb()!=off)throw new Exception("Highlight did not restore colors");
            using var ordinary=HelpService.CreateTextDialog("ordinary","Keep existing behavior");ordinary.Show();Application.DoEvents();var message=Message.Create(ordinary.Handle,0x100,(IntPtr)Keys.Space,IntPtr.Zero);typeof(Form).GetMethod("ProcessCmdKey",Flags)!.Invoke(ordinary,new object[]{message,Keys.Space});if(!ordinary.IsDisposed&&ordinary.Visible)throw new Exception("General dialog did not close");main.Close();
        });
    }
}
