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
        foreach(string language in new[]{"ko-KR","en-US"})Check(language+" area close and restore",()=>
        {
            var s=Config("close-"+language,language);
            s.CaptureTarget="Rectangle";s.Area=new(80,100,400,240);
            using var main=new MainForm(s,preview:true);
            main.ShowInTaskbar=false;main.Show();Application.DoEvents();
            var area=Field<AreaForm>(main,"area");
            foreach(int width in new[]{400,140,80,24})
            {
                area.SetArea(new Rectangle(80,100,width,150));area.Show();
                Call(main,"RefreshAreaCaptionActions");
                var original=area.CaptureArea;
                var close=area.CaptionClose;
                if(!close.Visible||close.Width!=area.CaptionMove.Width||close.Right>area.ClientSize.Width||
                    !area.CaptionActionBounds.Contains(close.Bounds)||close.AccessibleName!=L.T("target.noRecording"))
                    throw new Exception("Close placement "+width);
                if(width>=140&&(!area.CaptionRecord.Visible||area.CaptionMove.Right+2!=close.Left))
                    throw new Exception("Actions hidden "+width);
                area.CaptionMove.PerformClick();
                if(close.Top!=area.CaptionTop+2)throw new Exception("Bar alignment");
                foreach(string flag in new[]{"preparingRecording","recordingCompletionPending","recoveryDialogOpen"})
                {
                    Set(main,flag,true);Call(main,"RefreshAreaCaptionActions");
                    if(close.Enabled)throw new Exception(flag);
                    Set(main,flag,false);
                }
                area.UpdateCaptionActions(true,true,true,true,false);
                if(close.Enabled)throw new Exception("Recording");
                Call(main,"RefreshAreaCaptionActions");close.PerformClick();
                if(area.Visible||s.CaptureTarget!="NoRecording"||s.RectangleArea!=original)throw new Exception("Close "+width);
                Call(main,"UseCustomArea");
                if(area.CaptureArea!=original)throw new Exception("Restore "+width);
            }
        });
        Check("Area caption keeps drag space beside REC and releases focus on close",()=>
        {
            using var area=new AreaForm(new Rectangle(80,100,400,150));area.Show();
            foreach(bool recording in new[]{false,true})
            {
                area.UpdateCaptionActions(true,recording,true,true,false);
                bool label=false;
                for(int width=120;width<=260;width++)
                {
                    area.SetArea(new Rectangle(80,100,width,150));
                    if(!area.CaptionRecord.Visible||area.CaptionRecord.Width<54)continue;
                    label=true;
                    if(area.CaptionActionBounds.Left<AreaForm.MinimumDragWidth)throw new Exception($"Drag space {width} / {recording}");
                }
                if(!label)throw new Exception("REC label never shown");
            }
            area.UpdateCaptionActions(true,false,true,true,false);
            int requests=0;area.NoRecordingRequested+=()=>{requests++;area.Hide();};
            area.ActiveControl=area.CaptionClose;area.CaptionClose.PerformClick();area.Show();
            if(requests!=1||area.ActiveControl is not null)throw new Exception("Focus remains on close");
        });
        foreach(string language in new[]{"ko-KR","en-US"})Check(language+" title and no-recording notice",()=>
        {
            var s=Config("notice-"+language,language);
            s.CaptureTarget="NoRecording";
            using var main=new MainForm(s,preview:true);
            main.ShowInTaskbar=false;main.Show();Application.DoEvents();
            var notice=Field<Label>(main,"audioModeNotice");
            string expected=language=="ko-KR"?"녹화안함(스크린샷, 마우스효과 전용)":"No recording";
            if(main.Text!=L.T("main.windowTitle",Path.GetFileName(s.ConfigPath),"1.1.0")||
                !notice.Visible||notice.Text!=expected)throw new Exception(main.Text+" / "+notice.Text);
            var size=TextRenderer.MeasureText(notice.Text,notice.Font,Size.Empty,TextFormatFlags.SingleLine);
            if(size.Width>notice.ClientSize.Width||size.Height>notice.ClientSize.Height)
                throw new Exception($"Notice clipped: {size} in {notice.ClientSize}");
            var rec=Field<Button>(main,"record");
            using var bmp=new Bitmap(rec.Width,rec.Height);
            rec.DrawToBitmap(bmp,rec.ClientRectangle);
            bmp.Save(Path.Combine(directory,language+"-rec.png"));
            main.TargetImage("NoRecording").Save(Path.Combine(directory,language+"-icon.png"),System.Drawing.Imaging.ImageFormat.Png);
            if(!Enumerable.Range(0,bmp.Width).Any(x=>bmp.GetPixel(x,bmp.Height/2).G>200&&bmp.GetPixel(x,bmp.Height/2).B<60))throw new Exception("REC slash missing");
            main.Close();
        });
        Check("No recording / local and global / queued start / screenshot / settings",()=>
        {
            var s=Config("no-recording");
            if(s.LocalNoRecordingKey!=""||s.NoRecordingKey!="")throw new Exception("Unexpected default binding");
            s.LocalNoRecordingKey="Ctrl+F20";s.NoRecordingKey="Ctrl+F21";
            s.StartKey="F22";s.PauseKey="F23";s.ScreenshotKey="F24";
            using var form=new MainForm(s,preview:true);
            _=form.Handle;
            form.BuildTargetMenu();
            var menu=Field<ContextMenuStrip>(form,"targetMenu");
            if(menu.Items[0].Tag as string!="NoRecording"||menu.Items[0].Image==null||menu.Items[1].Tag as string!="Select")throw new Exception("Menu order");
            Set(form,"capturingScreenshot",true);
            Call(form,"ToggleRecordingCore",true);
            if(Field<object?>(form,"recordingStartAfterScreenshot")==null)throw new Exception("Missing pending request");
            if(!form.HandleFunctionKey(Keys.Control|Keys.F20))throw new Exception("Local key");
            Call(form,"ToggleRecordingCore",false);
            if(s.CaptureTarget!="NoRecording"||Field<object?>(form,"recordingStartAfterScreenshot")!=null||form.PreflightSettings()!=null)throw new Exception("Start not blocked");
            Set(form,"capturingScreenshot",false);
            Call(form,"UpdateTargetControls");
            if(Field<Control>(form,"record").Enabled||Field<Control>(form,"screenshot").Enabled)throw new Exception("Toolbar");
            form.SelectDisplay(Screen.PrimaryScreen!.DeviceName);
            if(!Field<Control>(form,"record").Enabled)throw new Exception("Recording not restored");
            Call(form,"WndProc",Message.Create(form.Handle,0x312,36,0));
            if(s.CaptureTarget!="NoRecording")throw new Exception("Global key");
            s.Save();var saved=new Settings(s.ConfigPath);
            if(saved.CaptureTarget!="NoRecording"||saved.LocalNoRecordingKey!="Ctrl+F20"||saved.NoRecordingKey!="Ctrl+F21"||
                saved.StartKey!="F22"||saved.PauseKey!="F23")throw new Exception("Saved bindings");
        });
        foreach(bool overlap in new[]{true,false})Check($"No recording / registration and countdown / overlap={overlap}",()=>
        {
            var s=Config("bindings-"+overlap);
            s.AllowOverlappingHotkeys=overlap;s.PassGlobalHotkeys=false;
            s.StartKey="F22";s.PauseKey="F23";s.ScreenshotKey="F24";s.RegionScreenshotKey="Ctrl+F19";s.NoRecordingKey="Ctrl+F21";
            using var form=new MainForm(s,preview:true);
            var observer=form.UseSimulatedKeyObserver();
            var ids=new HashSet<int>();
            form.RegisterHotkey=(_,id,_,_)=>{ids.Add(id);return true;};
            void Expect(bool enabled)
            {
                if(overlap)
                {
                    var config=Field<object>(observer,"configuration");
                    ids=((GlobalKeyObserver.Binding[])config.GetType().GetProperty("Bindings")!.GetValue(config)!).Select(b=>b.Id).ToHashSet();
                }
                if(ids.Contains(1)!=enabled||ids.Contains(2)!=enabled||ids.Contains(4)!=enabled||!ids.Contains(5)||!ids.Contains(36))
                    throw new Exception("Unexpected registration "+string.Join(",",ids));
                ids.Clear();Field<List<int>>(form,"hotkeys").Clear();
            }
            Set(form,"preview",false);
            try
            {
                Call(form,"RegisterKeys");Expect(true);
                var timer=Field<System.Windows.Forms.Timer>(form,"recordingDelayTimer");
                timer.Start();
                form.BuildTargetMenu();Field<ContextMenuStrip>(form,"targetMenu").Items[0].PerformClick();
                if(timer.Enabled||s.CaptureTarget!="NoRecording")throw new Exception("Countdown not cancelled");
                Expect(false);
                form.SelectDisplay(Screen.PrimaryScreen!.DeviceName);Expect(true);
            }
            finally{Set(form,"preview",true);}
        });
        Check("No recording restored / screenshot blocked until rectangle selected and mouse effects available",()=>
        {
            var s=Config("no-recording-reopen");
            var folder=Directory.CreateDirectory(Path.Combine(directory,Guid.NewGuid().ToString("N"))).FullName;
            s.OutputFolder=folder;s.CaptureTarget="NoRecording";s.ScreenshotFormat="PNG";s.ScreenshotCursor=false;
            s.RectangleArea=new Rectangle(Screen.PrimaryScreen!.Bounds.Location,new Size(128,96));
            using var form=new MainForm(s,preview:true);
            _=form.Handle;
            Call(form,"RestoreStartupTarget");
            Call(form,"UpdateRecordingVisual");
            if(Field<Control>(form,"record").Enabled)throw new Exception("Recording re-enabled on startup");
            bool before=s.MouseShowEffects;
            Call(form,"WndProc",Message.Create(form.Handle,0x312,20,0));
            if(s.MouseShowEffects==before)throw new Exception("Mouse effects unavailable");
            Rectangle? actual=null;
            form.ScreenshotFrameSource=request=>{actual=request.Area;return new byte[request.Area.Width*request.Area.Height*4];};
            Call(form,"WndProc",Message.Create(form.Handle,0x312,4,0));
            if(form.ScreenshotTask!=null||actual!=null)throw new Exception("Unexpected screenshot");
            Call(form,"UseCustomArea");
            Call(form,"WndProc",Message.Create(form.Handle,0x312,4,0));
            var until=Environment.TickCount64+5000;
            while(form.ScreenshotTask?.IsCompleted==false&&Environment.TickCount64<until){Application.DoEvents();Thread.Sleep(5);}
            if(form.ScreenshotTask?.IsCompletedSuccessfully!=true||actual!=s.RectangleArea)throw new Exception("Screenshot capture");
            using var image=new Bitmap(Directory.GetFiles(folder,"*.png").Single());
            if(image.Size!=actual.Value.Size)throw new Exception("Saved image size");
        });
        Check("No recording / one pixel outside / repeat and saved selection",()=>
        {
            var s=Config("no-recording-outside");
            var right=Screen.AllScreens.Max(m=>m.Bounds.Right);
            var original=new Rectangle(right-159,100,160,96);
            s.CaptureTarget="NoRecording";s.RectangleArea=original;s.ScreenshotFormat="PNG";s.ScreenshotCursor=false;s.ScreenshotSoundEnabled=false;
            s.OutputFolder=Directory.CreateDirectory(Path.Combine(directory,Guid.NewGuid().ToString("N"))).FullName;
            s.Save();
            s=new Settings(s.ConfigPath);
            using var form=new MainForm(s,preview:true);
            _=form.Handle;
            int reads=0;
            form.ScreenshotFrameSource=req=>{reads++;return new byte[req.Area.Width*req.Area.Height*4];};
            for(int i=0;i<2;i++)
            {
                Call(form,"RequestScreenshot");
                if(form.ScreenshotTask!=null||Field<bool>(form,"capturingScreenshot"))throw new Exception("Unexpected capture");
            }
            Call(form,"ReadSettingsCore",true);
            if(reads!=0||Directory.EnumerateFiles(s.OutputFolder,"*.png").Any()||
                s.RectangleArea!=original||new Settings(s.ConfigPath).RectangleArea!=original)
                throw new Exception("Invalid region captured or moved");
            Set(form,"presetDialogDepth",1);
            Call(form,"WndProc",Message.Create(form.Handle,0x312,4,0));
            if(form.ScreenshotTask!=null)throw new Exception("Preset shortcut bypass");
        });
        Check("No recording / warmup and FPS across container and target switches",()=>
        {
            var s=Config("no-recording-queue");
            s.Container="mp4";s.FixedFps=false;
            using var form=new MainForm(s,preview:true);
            _=form.Handle;
            var inputs=Field<Dictionary<string,Control>>(form,"inputs");
            var fixedOption=Field<RadioButton>(form,"fixedFpsChoice");
            var variableOption=Field<RadioButton>(form,"variableFpsChoice");
            Set(form,"advancedWarmupReady",true);
            Set(form,"advancedWarmupRunning",true);
            var queue=Field<Queue<AdvancedOptionWarmup.Work>>(form,"pendingAdvancedChecks");
            queue.Enqueue(new(AdvancedOptionWarmup.Identify(s),()=>Task.CompletedTask));
            Call(form,"SelectNoRecording");
            if(queue.Count!=0||AdvancedOptionWarmup.Current(s).Any()||
               AdvancedOptionWarmup.Build(s,[],[],_=>Task.FromResult(true)).Count!=0)throw new Exception("Warmup not suppressed");
            Set(form,"advancedWarmupReady",false);
            foreach(var container in new[]{"mp4","avi","mp4"})
            {
                ((ComboBox)inputs["Container"]).SelectedItem=container;
                Call(form,"UpdateRecordingVisual");
                Call(form,"RefreshAviFixedFps");
                if(fixedOption.Enabled||variableOption.Enabled||fixedOption.Checked!=(container=="avi"))
                    throw new Exception("FPS state: "+container);
            }
            Call(form,"UseCustomArea");
            if(!fixedOption.Enabled||!variableOption.Enabled||!variableOption.Checked)throw new Exception("FPS restore");
        });
        foreach(string target in new[]{"NoRecording","Audio","Webcam"})Check(target+" hidden drawing history and return shortcut",()=>
        {
            var s=Config("history-"+target);
            s.DrawingEnabled=true;s.CaptureTarget=target;s.LocalRectangleAreaKey="Ctrl+Shift+Z";
            using var form=new MainForm(s,preview:true);
            _=form.Handle;
            var doc=s.Drawing;
            for(int i=1;i<=2;i++)doc.Commit(new DrawingItem(DrawingTool.Line,[new PointF(.1f,.1f),new PointF(.2f*i,.8f)],new DrawingStyle(Color.Red.ToArgb())));
            doc.Undo();
            var controller=Field<DrawingController>(form,"drawingController");
            if(controller.HandleHistoryKey(Keys.Control|Keys.Z)||controller.HandleHistoryKey(Keys.Control|Keys.Shift|Keys.Z))
                throw new Exception("Hidden history consumed");
            if(!form.HandleLocalKeyMessage(0x100,Keys.Control|Keys.Shift|Keys.Z,false)||s.CaptureTarget!="Rectangle"||doc.Snapshot.Items.Length!=1)
                throw new Exception("Shortcut did not restore target");
            if(!controller.HandleHistoryKey(Keys.Control|Keys.Shift|Keys.Z)||doc.Snapshot.Items.Length!=2)
                throw new Exception("Lost redo history");
        });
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
            var settings=Config("defaults");if(!MainForm.TargetShortcutKeys.SequenceEqual(new string[]{"SelectAreaKey","RectangleAreaKey","DisplayMenuKey","WindowMenuKey","AudioMp3Key","SystemAudioToggleKey","MicrophoneToggleKey","WebcamToggleKey","CursorToggleKey","AudioM4aKey","WebcamOnlyKey","TextOverlayToggleKey","DrawingToggleKey","AudioOpusKey","AudioWavKey","WindowClientMenuKey","FpsDisplayKey","GameWindowMenuKey","PointerDisplayKey","ActiveWindowTargetKey","ActiveWindowClientTargetKey","NoRecordingKey","AudioFlacKey"})||MainForm.TargetShortcutKeys.Any(k=>Value(settings,k)!=""))throw new Exception("Defaults");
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
            Call(main,"RegisterKeys");var inputs=Field<Dictionary<string,Control>>(main,"inputs");if(!ids.SequenceEqual(new[]{8,9,10,11,12,13,14,15,16,17,18,21,23,24,25,26,27,29,32,33,34,36,37})||notices!=1||MainForm.TargetShortcutKeys.Any(k=>inputs[k].BackColor.ToArgb()!=Color.FromArgb(255,158,62).ToArgb()))throw new Exception("Registration/startup display");
            using(var dialog=main.CreateTargetShortcutDialog()){dialog.Show();Application.DoEvents();if(MainForm.TargetShortcutKeys.Any(k=>inputs[k].BackColor.ToArgb()!=Color.FromArgb(255,158,62).ToArgb()))throw new Exception("Failure color lost");dialog.Close();}
            Call(main,"RegisterKeys");if(notices!=1)throw new Exception("Repeated startup error");main.RegisterHotkey=(h,id,m,k)=>true;Call(main,"RegisterKeys");if(MainForm.TargetShortcutKeys.Any(k=>inputs[k].BackColor.ToArgb()==Color.FromArgb(255,158,62).ToArgb()))throw new Exception("Recovered color");
            Field<List<int>>(main,"hotkeys").Clear();Set(main,"preview",true);main.Close();
        });
        Check("Global message dispatch matches local functions / opens monitor and window submenus / busy and dialog guards",()=>
        {
            var settings=Config("dispatch");using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();var menu=Field<ContextMenuStrip>(main,"targetMenu");var inputs=Field<Dictionary<string,Control>>(main,"inputs");
            void Send(int id){var message=Message.Create(main.Handle,0x312,(IntPtr)id,IntPtr.Zero);typeof(MainForm).GetMethod("WndProc",Flags)!.Invoke(main,new object[]{message});}
            void CheckMenu(int id,string kind)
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
                    bool child=menu.Items.OfType<ToolStripMenuItem>().Single(i=>i.Tag as string==kind).DropDown.Visible;
                    if(!menu.Visible||!child)
                        throw new Exception($"Global menu {id}, opened={opened}, visible={menu.Visible}, child={child}, closed={closed}, "+
                            $"foreground={WindowCapture.GetForegroundWindow()==main.Handle}, state={main.WindowState}, modifiers={Control.ModifierKeys}");
                }
                finally{menu.Opened-=Opened;menu.Closed-=Closed;menu.Close();}
            }
            CheckMenu(10,"Display");
            CheckMenu(11,"Window");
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
