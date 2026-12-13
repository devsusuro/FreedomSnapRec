using System.Reflection;
using System.Text.Json;
using System.Diagnostics;

namespace FreedomSnapRec;
internal static class ImprovementTests
{
    internal static async Task Run(string directory)
    {
        directory=Path.GetFullPath(directory);Directory.CreateDirectory(directory);
        var results=new List<object>();
        void Check(string name,Action test){try{test();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}}
        void Raise(Control control,string method,object arg)=>typeof(Control).GetMethod(method,BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(control,new[]{arg});
        Check("Alt+1 / Alt+01 / Alt+D1 key mapping",()=>
        {
            foreach(var text in new[]{"Alt+1","Alt+01","Alt+D1"})if(Native.ParseKey(text)!=(0x4001u,49u))throw new Exception(text);
            if(Native.ParseKey("Alt+NumPad1").Key==49)throw new Exception("Numpad conflated");
        });
        Check("Direct key entry / Escape / clear",()=>
        {
            using var box=new HotkeyBox("Ctrl+F9");Raise(box,"OnEnter",EventArgs.Empty);
            var method=typeof(HotkeyBox).GetMethod("ProcessCmdKey",BindingFlags.NonPublic|BindingFlags.Instance)!;
            method.Invoke(box,new object[]{Message.Create(IntPtr.Zero,0,IntPtr.Zero,IntPtr.Zero),Keys.Alt|Keys.D1});
            if(box.Value!="Alt+1")throw new Exception(box.Value);
            Raise(box,"OnEnter",EventArgs.Empty);method.Invoke(box,new object[]{Message.Create(IntPtr.Zero,0,IntPtr.Zero,IntPtr.Zero),Keys.Escape});
            if(box.Value!="Alt+1")throw new Exception("Escape failed");box.ClearShortcut();if(box.Value!=""||box.Text!=L.T("ui.114"))throw new Exception("Clear failed");
        });
        Check("One tap / repeat delay / right double click / red border",()=>
        {
            using var area=new AreaForm(new Rectangle(100,150,600,448));int requested=0;area.RecordRequested+=()=>requested++;
            var before=area.CaptureArea;Raise(area,"OnKeyDown",new KeyEventArgs(Keys.Right));
            // Multiple OS key repeats within the initial delay must not cause extra motion.
            Raise(area,"OnKeyDown",new KeyEventArgs(Keys.Right));Raise(area,"OnKeyDown",new KeyEventArgs(Keys.Right));
            var until=DateTime.UtcNow.AddMilliseconds(45);while(DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(2);}
            Raise(area,"OnKeyUp",new KeyEventArgs(Keys.Right));
            if(area.CaptureArea.X-before.X!=1)throw new Exception("Single tap did not move exactly 1 pixel");
            Raise(area,"OnKeyDown",new KeyEventArgs(Keys.Right));int holdStart=area.CaptureArea.X;
            until=DateTime.UtcNow.AddMilliseconds(180);while(DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(2);}
            Raise(area,"OnKeyUp",new KeyEventArgs(Keys.Right));if(area.CaptureArea.X-holdStart<2)throw new Exception("100ms repeat delay not applied");
            Raise(area,"OnMouseDoubleClick",new MouseEventArgs(MouseButtons.Right,2,20,10,0));if(requested!=0)throw new Exception("Right double click starts recording");
            Raise(area,"OnMouseDoubleClick",new MouseEventArgs(MouseButtons.Left,2,20,10,0));if(requested!=1)throw new Exception("Left double click broken");
            area.Locked=true;if(area.BorderColor!=Color.Red)throw new Exception("Recording border is not red");area.Paused=true;if(area.BorderColor!=Color.DarkOrange)throw new Exception("Paused border incorrect");
        });
        Check("Shift arrows resize right/bottom / one pixel / repeat / fixed origin / recording locks",()=>
        {
            using var area=new AreaForm(new Rectangle(100,150,600,448));
            void Key(Keys key){Raise(area,"OnKeyDown",new KeyEventArgs(key));Raise(area,"OnKeyUp",new KeyEventArgs(key));}
            foreach(var (key,delta) in new[]{(Keys.Left,new Size(-1,0)),(Keys.Right,new Size(1,0)),(Keys.Up,new Size(0,-1)),(Keys.Down,new Size(0,1))})
            {
                var before=area.CaptureArea;Key(Keys.Shift|key);
                if(area.CaptureArea.Location!=before.Location||area.CaptureArea.Size!=before.Size+delta)throw new Exception("Wrong resize edge: "+key);
            }
            var start=area.CaptureArea;Raise(area,"OnKeyDown",new KeyEventArgs(Keys.Shift|Keys.Right));
            Raise(area,"OnKeyDown",new KeyEventArgs(Keys.Shift|Keys.Right));
            var until=DateTime.UtcNow.AddMilliseconds(45);while(DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(2);}
            if(area.CaptureArea.Width!=start.Width+1)throw new Exception("Resize repeats before initial delay");
            until=DateTime.UtcNow.AddMilliseconds(150);while(DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(2);}
            Raise(area,"OnKeyUp",new KeyEventArgs(Keys.Right));
            if(area.CaptureArea.Width<start.Width+3||area.CaptureArea.Location!=start.Location)throw new Exception("Held resize did not repeat or moved origin");
            area.SetArea(new Rectangle(100,150,16,16));Key(Keys.Shift|Keys.Left);Key(Keys.Shift|Keys.Up);
            if(area.CaptureArea!=new Rectangle(100,150,16,16))throw new Exception("Minimum size / origin changed");
            area.Locked=true;start=area.CaptureArea;Key(Keys.Shift|Keys.Right);Key(Keys.Shift|Keys.Down);
            if(area.CaptureArea!=start)throw new Exception("Recording resize changed size or moved instead");
            Key(Keys.Right);if(area.CaptureArea.X!=start.X+1)throw new Exception("Recording movement blocked");
            area.MovementLocked=true;start=area.CaptureArea;Key(Keys.Left);Key(Keys.Shift|Keys.Right);
            if(area.CaptureArea!=start)throw new Exception("Saving lock ignored");
        });
        Check("Window/display/audio to rectangle restores drag and arrow movement",()=>
        {
            var settings=new Settings(Path.Combine(directory,"rectangle-movement.ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
            using var main=new MainForm(settings);main.ShowInTaskbar=false;main.Opacity=0;main.Show();Application.DoEvents();
            var flags=BindingFlags.NonPublic|BindingFlags.Instance;
            var area=(AreaForm)typeof(MainForm).GetField("area",flags)!.GetValue(main)!;
            void Call(string name)=>typeof(MainForm).GetMethod(name,flags)!.Invoke(main,null);
            using var fixture=new Form{Text="Rectangle movement fixture",StartPosition=FormStartPosition.Manual,Location=new Point(200,200),Size=new Size(360,280),ShowInTaskbar=false,Opacity=0};
            fixture.Show();Application.DoEvents();var target=WindowCapture.Enumerate(includeOwnProcess:true).Single(w=>w.Handle==fixture.Handle);
            foreach(var previous in new[]{"Window","Display","Audio"})
            {
                if(previous=="Window")main.SelectWindow(target);else if(previous=="Display")main.SelectDisplay(Screen.AllScreens[0].DeviceName);else main.SelectAudioOnly("AAC");
                Call("UpdateRecordingVisual");if(!area.MovementLocked)throw new Exception("Fixed target not locked");
                Call("UseCustomArea");area.SetArea(new Rectangle(100,150,600,448));
                if(area.MovementLocked||area.FixedArea||area.Locked||!area.Visible)throw new Exception("Stale interaction lock after "+previous);
                var before=area.CaptureArea;Raise(area,"OnKeyDown",new KeyEventArgs(Keys.Right));Raise(area,"OnKeyUp",new KeyEventArgs(Keys.Right));
                if(area.CaptureArea.X!=before.X+1)throw new Exception("Arrow blocked after "+previous);
                // Exercise the real drag handler without moving the user's mouse.
                before=area.CaptureArea;
                typeof(AreaForm).GetField("initial",flags)!.SetValue(area,area.Bounds);
                typeof(AreaForm).GetField("dragStart",flags)!.SetValue(area,new Point(Cursor.Position.X-7,Cursor.Position.Y-5));
                typeof(AreaForm).GetField("dragging",flags)!.SetValue(area,true);
                Raise(area,"OnMouseMove",new MouseEventArgs(MouseButtons.Left,0,20,10,0));
                Raise(area,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,20,10,0));
                if(area.CaptureArea.Location!=before.Location+new Size(7,5))throw new Exception("Drag blocked after "+previous);
                Raise(area,"OnKeyDown",new KeyEventArgs(Keys.Shift|Keys.Down));Raise(area,"OnKeyUp",new KeyEventArgs(Keys.Down));
                if(area.CaptureArea.Height!=before.Height+1)throw new Exception("Resize blocked after "+previous);
            }
            main.Close();
        });
        Check("Wheel scrolls form without changing focused selection",()=>
        {
            using var form=new Form();using var panel=new FlowLayoutPanel{AutoScroll=true,Size=new Size(300,120)};
            form.Controls.Add(panel);var combo=new ComboBox();combo.Items.AddRange(new[]{"First","Second"});combo.SelectedIndex=0;panel.Controls.Add(combo);panel.Controls.Add(new Label{Height=600,Width=260});
            form.ShowInTaskbar=false;form.Opacity=0;form.Show();panel.PerformLayout();
            var filter=new FormWheelFilter(form,panel);var message=Message.Create(combo.Handle,0x20A,(IntPtr)(-120<<16),IntPtr.Zero);
            if(!filter.PreFilterMessage(ref message)||combo.SelectedIndex!=0||panel.AutoScrollPosition.Y>=0)throw new Exception("Wheel routing failed");
        });
        Check("INI keyframe / disabled hotkeys persistence",()=>
        {
            var settings=new Settings(Path.Combine(directory,"test.ini")){KeyframeUnit="Frames",KeyframeInterval=30,StartKey="Alt+1",PauseKey=""};settings.Save();var reload=new Settings(settings.ConfigPath);
            if(reload.KeyframeInterval!=30||reload.StartKey!="Alt+1"||reload.PauseKey!="")throw new Exception("INI persistence failed");
        });
        Check("Editable TXT help reload / missing fallback",()=>
        {
            var folder=Path.Combine(directory,"help");Directory.CreateDirectory(folder);using var service=new HelpService(folder);
            var path=Path.Combine(folder,"test.txt");File.WriteAllText(path,"한글 도움말 첫 내용",System.Text.Encoding.UTF8);
            if(service.Read("test","fallback")!="한글 도움말 첫 내용")throw new Exception("UTF8 read failed");
            File.WriteAllText(path,"수정된 설명",System.Text.Encoding.UTF8);if(service.Read("test","fallback")!="수정된 설명")throw new Exception("Help not reloaded");
            if(!service.Read("missing","기본 설명").Contains("기본 설명"))throw new Exception("Missing fallback failed");
            string original="첫 번째 줄\n\n둘째 줄\r\n셋째 줄\r넷째 줄";
            File.WriteAllText(path,original,System.Text.Encoding.UTF8);
            using var view=new TextBox{Multiline=true,Text=service.Read("test","fallback")};view.CreateControl();
            if(view.Lines.Length!=5||view.Lines[1]!=""||view.Lines[4]!="넷째 줄")throw new Exception("Help line breaks / blank lines not displayed");
            if(File.ReadAllText(path)!=original)throw new Exception("User TXT modified while reading");
        });
        Check("Program name / editable program info TXT",()=>
        {
            const string expected="이 프로그램은 ChatGPT 6.1 으로 제작되었습니다. (2026-10)";
            var path=Path.Combine(directory,"program_info.txt");File.WriteAllText(path,expected,System.Text.Encoding.UTF8);
            if(HelpService.ReadProgramInfo(path)!=expected)throw new Exception("Program text incorrect");
            File.WriteAllText(path,"수정된 프로그램정보",System.Text.Encoding.UTF8);if(HelpService.ReadProgramInfo(path)!="수정된 프로그램정보")throw new Exception("Info not reloaded");
            if(HelpService.ReadProgramInfo(Path.Combine(directory,"missing-info.txt"))!=expected)throw new Exception("Info fallback incorrect");
            if(Assembly.GetExecutingAssembly().GetName().Name!="FreedomSnapRec")throw new Exception("Assembly name not renamed");
            using var main=new MainForm(new Settings(Path.Combine(directory,"name.ini")),preview:true);if(!main.Text.StartsWith("FreedomSnapRec"))throw new Exception("Window name not renamed");
        });
        Check("Full display hides overlay / toggle cannot reveal / custom restores",()=>
        {
            var settings=new Settings(Path.Combine(directory,"overlay.ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
            using var main=new MainForm(settings);main.ShowInTaskbar=false;main.Opacity=0;main.Show();Application.DoEvents();
            var inputs=(Dictionary<string,Control>)typeof(MainForm).GetField("inputs",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
            var area=(AreaForm)typeof(MainForm).GetField("area",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
            main.SelectDisplay(Screen.AllScreens[0].DeviceName);if(area.Visible||settings.Area!=Screen.AllScreens[0].Bounds)throw new Exception("Full display overlay visible or capture altered");
            typeof(MainForm).GetMethod("ToggleArea",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(main,null);if(area.Visible)throw new Exception("Full overlay revealed by toggle");
            typeof(MainForm).GetMethod("UseCustomArea",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(main,null);if(!area.Visible)throw new Exception("Custom overlay not restored");
            main.SelectDisplay(Screen.AllScreens[0].DeviceName);var bounds=settings.Area;main.Close();var loaded=new Settings(settings.ConfigPath);if(loaded.Area!=bounds)throw new Exception("Hidden overlay geometry overwrote full capture bounds");
        });
        Check("Bottom corners hit testing / cursor / fixed opposite corner",()=>
        {
            using var area=new AreaForm(new Rectangle(100,150,600,448));
            var left=new Point(5,area.Height-5);var right=new Point(area.Width-5,area.Height-5);
            if(area.CornerAt(left)!=-1||area.CornerAt(right)!=1||area.CornerAt(new Point(5,5))!=0||area.CornerAt(new Point(area.Width-5,5))!=0)throw new Exception("Corner hit regions incorrect");
            Raise(area,"OnMouseMove",new MouseEventArgs(MouseButtons.None,0,left.X,left.Y,0));if(area.Cursor!=Cursors.SizeNESW)throw new Exception("Left cursor incorrect");
            Raise(area,"OnMouseMove",new MouseEventArgs(MouseButtons.None,0,right.X,right.Y,0));if(area.Cursor!=Cursors.SizeNWSE)throw new Exception("Right cursor incorrect");
            var before=area.Bounds;var resized=AreaForm.ResizeFrom(before,-1,new Size(-40,20));
            if(resized.Right!=before.Right||resized.Top!=before.Top||resized.Width!=before.Width+40||resized.Height!=before.Height+20)throw new Exception("Left corner anchoring incorrect");
            resized=AreaForm.ResizeFrom(before,1,new Size(40,20));if(resized.Location!=before.Location||resized.Width!=before.Width+40)throw new Exception("Right corner anchoring incorrect");
            resized=AreaForm.ResizeFrom(before,-1,new Size(99999,-99999));if(resized.Width<24||resized.Height<54||resized.Right!=before.Right)throw new Exception("Minimum resize invalid");
            area.Locked=true;if(area.CornerAt(left)!=0)throw new Exception("Recording resize not locked");
        });
        Check("Display full selection / physical bounds / INI persistence",()=>
        {
            var settings=new Settings(Path.Combine(directory,"display.ini"));
            using var main=new MainForm(settings,preview:true);
            var inputs=(Dictionary<string,Control>)typeof(MainForm).GetField("inputs",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
            main.BuildTargetMenu();var menu=(ContextMenuStrip)typeof(MainForm).GetField("targetMenu",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
            if(((ToolStripMenuItem)menu.Items[2]).DropDownItems.Count!=Screen.AllScreens.Length)throw new Exception("Display list incomplete");
            for(int i=0;i<Screen.AllScreens.Length;i++)
            {
                main.SelectDisplay(Screen.AllScreens[i].DeviceName);
                if(settings.CaptureDisplay!=Screen.AllScreens[i].DeviceName||settings.Area!=Screen.AllScreens[i].Bounds)throw new Exception("Physical display bounds incorrect");
                if(inputs.ContainsKey("W")||inputs.ContainsKey("H"))throw new Exception("Removed dimensions still present");
            }
            settings.Save();var loaded=new Settings(settings.ConfigPath);if(loaded.CaptureDisplay!=settings.CaptureDisplay||loaded.Area!=settings.Area)throw new Exception("Display selection not persisted");
            typeof(MainForm).GetMethod("UseCustomArea",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(main,null);if(settings.CaptureDisplay!=""||inputs.ContainsKey("W"))throw new Exception("Custom area switch failed");
        });
        Check("Compact toolbar / expand restore / INI persistence",()=>
        {
            var settings=new Settings(Path.Combine(directory,"window.ini")){WindowWidth=820,WindowHeight=720};
            using(var main=new MainForm(settings,preview:true))
            {
                main.ShowInTaskbar=false;main.Opacity=0;main.Show();main.PerformLayout();var expanded=main.Size;
                var toggle=typeof(MainForm).GetMethod("ToggleCompact",BindingFlags.NonPublic|BindingFlags.Instance)!;
                toggle.Invoke(main,null);main.PerformLayout();
                var panel=(Control)typeof(MainForm).GetField("panel",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
                var arrow=(Button)typeof(MainForm).GetField("compactButton",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
                var rec=(Button)typeof(MainForm).GetField("record",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
                if(panel.Visible||arrow.Text!="▼"||!rec.Visible||arrow.Left<rec.Right||main.Height>=expanded.Height)throw new Exception("Compact toolbar layout incorrect");
                using(var bitmap=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(bitmap,new Rectangle(Point.Empty,main.Size));bitmap.Save(Path.Combine(directory,"compact.png"));}
                toggle.Invoke(main,null);if(main.Size!=expanded||!panel.Visible||arrow.Text!="▲")throw new Exception("Expanded size not restored");
                using(var bitmap=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(bitmap,new Rectangle(Point.Empty,main.Size));bitmap.Save(Path.Combine(directory,"expanded.png"));}
                toggle.Invoke(main,null);main.Close();
            }
            var reloaded=new Settings(settings.ConfigPath);if(!reloaded.CompactWindow||reloaded.WindowWidth!=820||reloaded.WindowHeight!=720)throw new Exception("Compact INI state not persisted");
            using var restored=new MainForm(reloaded,preview:true);restored.ShowInTaskbar=false;restored.Opacity=0;restored.Show();
            var restoredPanel=(Control)typeof(MainForm).GetField("panel",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(restored)!;
            if(restoredPanel.Visible||restored.Height>=720)throw new Exception("Startup compact state not restored");restored.Close();
        });
        Check("Recording toolbar / elapsed time / pause resume",()=>
        {
            var ini=Path.Combine(directory,"toolbar.ini");
            var settings=new Settings(ini);
            using var main=new MainForm(settings,preview:true);main.ShowInTaskbar=false;main.Opacity=0;main.Show();main.PerformLayout();
            T Field<T>(string name)=>(T)typeof(MainForm).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
            var save=Field<Button>("saveButton");var rec=Field<Button>("record");var pause=Field<PauseButton>("pause");var arrow=Field<Button>("compactButton");
            var info=Field<Button>("infoButton");var folder=Field<Button>("folderButton");var time=Field<Label>("recordingTime");
            if(pause.Enabled||pause.IsPaused||pause.AccessibleName!="일시정지"||!save.Visible||time.Visible)throw new Exception("Idle state incorrect");
            var toggle=typeof(MainForm).GetMethod("ToggleCompact",BindingFlags.NonPublic|BindingFlags.Instance)!;
            toggle.Invoke(main,null);
            if(!save.Visible||!save.Enabled||time.Visible)throw new Exception("Compact idle must show settings save instead of elapsed time");
            toggle.Invoke(main,null);
            if(pause.PointToScreen(Point.Empty).X<rec.PointToScreen(new Point(rec.Width,0)).X||arrow.PointToScreen(Point.Empty).X<pause.PointToScreen(new Point(pause.Width,0)).X||folder.Parent!=Field<Dictionary<string,Control>>("inputs")["OutputFolder"].Parent)throw new Exception("Button placement incorrect");
            var session=new RecordingSession(settings);typeof(MainForm).GetField("session",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(main,session);
            typeof(RecordingSession).GetProperty("Active")!.SetValue(session,true);
            var clock=(Stopwatch)typeof(RecordingSession).GetField("elapsed",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(session)!;
            var refresh=typeof(MainForm).GetMethod("UpdateRecordingVisual",BindingFlags.NonPublic|BindingFlags.Instance)!;
            clock.Start();Thread.Sleep(1100);refresh.Invoke(main,null);main.PerformLayout();
            if(save.Visible||!time.Visible||time.Text!="00:00:01"||!pause.Enabled||rec.Text!="■ 정지")throw new Exception("Recording state incorrect");
            var overlay=Field<AreaForm>("area");
            if(overlay.RecordingTime!=time.Text||!overlay.BarText.Contains(time.Text+"  녹화 영역 크기 고정"))throw new Exception("Overlay recording time not synchronized");
            toggle.Invoke(main,null);
            if(save.Visible||!time.Visible)throw new Exception("Compact recording must show elapsed time");
            toggle.Invoke(main,null);
            var savePoint=save.Parent!.PointToScreen(save.Location);var timePoint=time.Parent!.PointToScreen(time.Location);
            if(savePoint!=timePoint||time.PointToScreen(Point.Empty).X>=rec.PointToScreen(Point.Empty).X)throw new Exception("Time does not replace save left of REC");
            pause.PerformClick();var held=session.Elapsed;Thread.Sleep(120);if(!pause.IsPaused||pause.AccessibleName!="재개"||session.Elapsed!=held)throw new Exception("Pause time not frozen");
            if(overlay.RecordingTime!=time.Text||!overlay.Paused)throw new Exception("Overlay pause time not synchronized");
            pause.PerformClick();Thread.Sleep(40);if(pause.IsPaused||pause.AccessibleName!="일시정지"||session.Elapsed<=held)throw new Exception("Resume clock failed");
            using(var bitmap=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(bitmap,new Rectangle(Point.Empty,main.Size));bitmap.Save(Path.Combine(directory,"toolbar-recording.png"));}
            clock.Stop();typeof(RecordingSession).GetProperty("Active")!.SetValue(session,false);refresh.Invoke(main,null);
            if(!save.Visible||time.Visible||pause.Enabled||pause.IsPaused||pause.AccessibleName!="일시정지")throw new Exception("Stop state incorrect");
            if(overlay.RecordingTime!=""||overlay.BarText.Contains("녹화 영역 크기 고정"))throw new Exception("Overlay time remains when idle");
            toggle.Invoke(main,null);
            if(!save.Visible||!save.Enabled||time.Visible)throw new Exception("Compact stop must restore settings save");
            toggle.Invoke(main,null);
            if(MainForm.FormatElapsed(TimeSpan.FromSeconds(3661))!="01:01:01"||MainForm.FormatElapsed(TimeSpan.FromHours(25))!="25:00:00")throw new Exception("Hour formatting");
            using(var bitmap=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(bitmap,new Rectangle(Point.Empty,main.Size));bitmap.Save(Path.Combine(directory,"toolbar-idle.png"));}
            main.Close();
        });
        Check("Long error stays one line / compact toolbar visible / scrollable details",()=>
        {
            using var main=new MainForm(new Settings(Path.Combine(directory,"long-error.ini")),preview:true);
            main.ShowInTaskbar=false;main.Opacity=0;main.Show();main.PerformLayout();
            string message="NVIDIA 인코더 초기화 실패\n"+string.Join("\n",Enumerable.Range(0,300).Select(i=>$"FFmpeg 상세 오류 {i}: 드라이버/API 지원 확인"));
            var label=(Label)typeof(MainForm).GetField("status",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
            int before=label.Height;main.SetStatus(message,showDialog:false);main.PerformLayout();
            if(label.AutoSize||!label.AutoEllipsis||label.Height!=before||label.Text.Contains('\n')||label.Text.Contains('\r')||!main.StatusNeedsDetails(message))throw new Exception("Status is not restricted to one line");
            if(!main.StatusNeedsDetails(new string('가',500))||main.StatusNeedsDetails("준비"))throw new Exception("Width overflow detection failed");
            var toggle=typeof(MainForm).GetMethod("ToggleCompact",BindingFlags.NonPublic|BindingFlags.Instance)!;
            toggle.Invoke(main,null);main.PerformLayout();
            foreach(var name in new[]{"record","pause","compactButton","saveButton"})
            {
                var button=(Button)typeof(MainForm).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
                var bounds=main.RectangleToClient(button.RectangleToScreen(button.ClientRectangle));
                if(!button.Visible||!main.ClientRectangle.Contains(bounds))throw new Exception("Compact error hides button: "+name);
            }
            using(var dialog=HelpService.CreateTextDialog("오류 상세",message))
            {
                var text=dialog.Controls.OfType<TextBoxBase>().Single();
                if(text.Lines.Length!=301||!text.ReadOnly||((TextBox)text).ScrollBars!=ScrollBars.Vertical||!text.Text.Contains("상세 오류 299"))throw new Exception("Error details truncated or not scrollable");
            }
            using(var bitmap=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(bitmap,new Rectangle(Point.Empty,main.Size));bitmap.Save(Path.Combine(directory,"compact-long-error.png"));}
            main.Close();
        });
        SynchronizationContext.SetSynchronizationContext(null);
        foreach(var codec in new[]{"H264","HEVC","AV1","MPEG4"})
        foreach(var interval in new[]{1,30})
        {
            try
            {
                var settings=new Settings(Path.Combine(directory,"encoding.ini")){Codec=codec,KeyframeUnit="Frames",KeyframeInterval=interval,Fps=30,Area=new Rectangle(0,0,320,240)};
                var path=Path.Combine(directory,codec+"-"+interval+".mp4");var args=new List<string>{"-hide_banner","-y","-f","lavfi","-i","testsrc2=size=320x240:rate=30:duration=3"};
                args.AddRange(VideoEncodingOptions.Build(settings));args.Add(path);
                var encoded=await RecordingSession.RunFfmpeg(args);if(encoded.Code!=0)throw new Exception(encoded.Log);
                var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"tools","ffprobe.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
                foreach(var arg in new[]{"-v","error","-select_streams","v:0","-show_frames","-show_entries","frame=key_frame,best_effort_timestamp_time","-of","json",path})info.ArgumentList.Add(arg);
                using var probe=Process.Start(info)!;var text=await probe.StandardOutput.ReadToEndAsync();await probe.WaitForExitAsync();
                using var json=JsonDocument.Parse(text);var frames=json.RootElement.GetProperty("frames").EnumerateArray().ToArray();
                var keyframes=frames.Select((f,i)=>(f,i)).Where(x=>x.f.GetProperty("key_frame").GetInt32()==1).Select(x=>x.i).ToArray();
                if(frames.Length!=90||!Enumerable.Range(0,90).Where(i=>i%interval==0).All(keyframes.Contains))throw new Exception("Keyframes="+string.Join(',',keyframes)+" frames="+frames.Length);
                results.Add(new{name=codec+" keyframe interval "+interval,passed=true,keyframes});
            }
            catch(Exception e){results.Add(new{name=codec+" keyframe interval "+interval,passed=false,error=e.ToString()});}
        }
        File.WriteAllText(Path.Combine(directory,"improvement-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
}
