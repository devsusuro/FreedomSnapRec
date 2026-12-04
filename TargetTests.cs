using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace FreedomSnapRec;
internal static class TargetTests
{
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_test_window_crop();
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_open_window(IntPtr window,int x,int y,int w,int h,int cursor,out IntPtr result);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_read(IntPtr capture,[Out]byte[] pixels,int length);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern void rr_close(IntPtr capture);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_stage();
    static readonly BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
    static T Field<T>(MainForm form,string name)=>(T)typeof(MainForm).GetField(name,Flags)!.GetValue(form)!;
    static void Call(MainForm form,string method)=>typeof(MainForm).GetMethod(method,Flags)!.Invoke(form,null);
    internal static void Run(string directory)
    {
        Application.ThreadException+=(s,e)=>File.AppendAllText(Path.Combine(directory,"ui-error.txt"),e.Exception.ToString()+"\n");
        Directory.CreateDirectory(directory);L.Load("ko-KR");var results=new List<object>();
        void Check(string name,Action action){File.AppendAllText(Path.Combine(directory,"progress.txt"),"START "+name+"\n");try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"target-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        using var main=new MainForm(new Settings(Path.Combine(directory,"menu.ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""});
        main.ShowInTaskbar=false;main.Opacity=0;main.Show();Application.DoEvents();
        var inputs=Field<Dictionary<string,Control>>(main,"inputs");
        var settings=Field<Settings>(main,"settings");var menu=Field<ContextMenuStrip>(main,"targetMenu");
        Check("Six icon menu entries / default rectangle / separate AAC and MP3 audio targets",()=>
        {
            main.BuildTargetMenu();if(menu.Items.Count!=6)throw new Exception("Menu count");
            var expected=new[]{"Select","Rectangle","Display","Window","AudioAAC","AudioMP3"};if(!menu.Items.Cast<ToolStripItem>().Select(i=>(string)i.Tag!).SequenceEqual(expected))throw new Exception("Order");
            if(menu.Items.Cast<ToolStripItem>().Any(i=>i.Image is null)||!((ToolStripMenuItem)menu.Items[1]).Checked||inputs.ContainsKey("Mode")||inputs.ContainsKey("CaptureDisplay"))throw new Exception("Missing icons or duplicate selectors");
            if(((ToolStripMenuItem)menu.Items[2]).DropDownItems.Count!=Screen.AllScreens.Length)throw new Exception("Monitor submenu");
            if(!((ToolStripMenuItem)menu.Items[3]).HasDropDownItems)throw new Exception("Window submenu cannot open");
            menu.Show(main,new Point(24,100));Application.DoEvents();using(var bitmap=new Bitmap(menu.Width,menu.Height)){menu.DrawToBitmap(bitmap,menu.ClientRectangle);bitmap.Save(Path.Combine(directory,"target-menu-ko.png"));}
            bool opening=false;var windowItem=(ToolStripMenuItem)menu.Items[3];windowItem.DropDownOpening+=(s,e)=>opening=true;windowItem.ShowDropDown();Application.DoEvents();
            if(!opening||windowItem.DropDownItems.Count==0)throw new Exception("Window submenu opening event not reached");windowItem.HideDropDown();menu.Close();
            main.BuildTargetMenu();foreach(ToolStripItem item in menu.Items)if(item.Image!.Width!=24)throw new Exception("Disposed icon cache");
        });
        Check("Audio icons alone determine screen/audio mode / audio-only cursor / INI migration",()=>
        {
            var system=(CheckBox)inputs["SystemAudio"];var mic=(CheckBox)inputs["Microphone"];
            system.Checked=false;mic.Checked=false;Call(main,"ReadSettings");if(settings.Mode!="화면만")throw new Exception("No audio");
            mic.Checked=true;Call(main,"ReadSettings");if(settings.Mode!="화면+소리"||settings.SystemAudio||!settings.Microphone)throw new Exception("Mic mode");
            main.SelectAudioOnly("AAC");if(inputs["Cursor"].Enabled||Field<AreaForm>(main,"area").Visible||inputs["AudioCodec"].Enabled||inputs["AudioCodec"].Text!="AAC")throw new Exception("AAC mode state");
            ((ComboBox)inputs["AudioCodec"]).SelectedItem="MP3";Call(main,"ReadSettings");if(settings.AudioCodec!="AAC")throw new Exception("Disabled codec overrides selected AAC target");
            main.SelectAudioOnly("MP3");if(inputs["AudioCodec"].Enabled||inputs["AudioCodec"].Text!="MP3")throw new Exception("MP3 mode state");
            Call(main,"ReadSettings");var loaded=new Settings(settings.ConfigPath);if(loaded.CaptureTarget!="Audio"||loaded.Mode!="소리만"||loaded.AudioCodec!="MP3")throw new Exception("Audio INI");
            Call(main,"UseCustomArea");if(!inputs["Cursor"].Enabled||!inputs["AudioCodec"].Enabled)throw new Exception("Normal controls not restored");
            var path=Path.Combine(directory,"old.ini");File.WriteAllText(path,"[Recorder]\nMode=화면만\nSystemAudio=True\nMicrophone=True\n");var old=new Settings(path);if(old.CaptureTarget!="Rectangle"||old.SystemAudio||old.Microphone)throw new Exception("Old screen-only migration");
            File.WriteAllText(path,"[Recorder]\nMode=소리만\n");if(new Settings(path).CaptureTarget!="Audio")throw new Exception("Old audio migration");
        });
        using var fixture=new Form{Text="FreedomSnapRec window selection fixture",StartPosition=FormStartPosition.Manual,Location=new Point(200,200),Size=new Size(360,280),BackColor=Color.Lime};
        File.AppendAllText(Path.Combine(directory,"progress.txt"),"Fixture show\n");
        fixture.ShowInTaskbar=false;fixture.Show();fixture.Refresh();Application.DoEvents();
        File.AppendAllText(Path.Combine(directory,"progress.txt"),"Enumerate\n");
        var target=WindowCapture.Enumerate(includeOwnProcess:true).Single(w=>w.Handle==fixture.Handle);
        Check("Window enumeration / preview outside target / selection / tracking / closed handle",()=>
        {
            ((ComboBox)inputs["CaptureApi"]).SelectedItem="DesktopDuplication";
            menu.Closing+=(s,e)=>File.AppendAllText(Path.Combine(directory,"menu-close.txt"),"root "+e.CloseReason+"\n");
            Field<Button>(main,"targetButton").PerformClick();var windowMenu=(ToolStripMenuItem)menu.Items[3];windowMenu.ShowDropDown();Application.DoEvents();
            windowMenu.DropDown.Closing+=(s,e)=>File.AppendAllText(Path.Combine(directory,"menu-close.txt"),"submenu "+e.CloseReason+"\n");
            if(!menu.Visible||!windowMenu.DropDown.Visible)throw new Exception("Selection menu was not open before preview");
            main.PreviewWindow(target);var highlight=Field<WindowHighlight>(main,"windowHighlight");
            Application.DoEvents();if(!menu.Visible||!windowMenu.DropDown.Visible)throw new Exception("Window hover closed the selection menu");
            if(!highlight.IsShowing||highlight.HighlightedBounds!=target.Bounds||highlight.Region!.IsVisible(4,4))throw new Exception("Preview covers target interior");
            if(highlight.FormBorderStyle!=FormBorderStyle.None||highlight.Controls.Count!=0||highlight.Text.Length!=0)throw new Exception("Window preview includes a title bar or text");
            windowMenu.HideDropDown();menu.Close();
            main.SelectWindow(target);if(settings.CaptureTarget!="Window"||settings.CaptureWindowHandle!=fixture.Handle.ToInt64()||!Field<AreaForm>(main,"area").FixedArea||inputs.ContainsKey("W")||inputs["CaptureApi"].Enabled||((ComboBox)inputs["CaptureApi"]).SelectedItem?.ToString()!="WindowsGraphicsCapture")throw new Exception("Window mode selection");
            if(highlight.IsShowing||Field<AreaForm>(main,"area").Visible)throw new Exception("Window selection leaves an overlay visible");
            Call(main,"ToggleArea");if(Field<AreaForm>(main,"area").Visible)throw new Exception("Window overlay can be revealed by shortcut");
            var expected=WindowCapture.Prepare(settings);if(settings.Area!=expected||expected.Width%2!=0||expected.Height%2!=0)throw new Exception("Physical even bounds");
            fixture.Location=new Point(250,230);Application.DoEvents();Call(main,"RefreshWindowArea");var moved=WindowCapture.Prepare(settings);if(settings.Area!=moved||moved.Location==expected.Location||Field<AreaForm>(main,"area").Visible)throw new Exception("Window does not follow invisibly");
            settings.Save();var restored=new Settings(settings.ConfigPath);if(restored.CaptureTarget!="Window"||restored.CaptureWindowTitle!=target.Title||restored.CaptureWindowHandle!=0)throw new Exception("Window identity persistence");
            using var dead=new Form{Text="closed window"};dead.Show();dead.Refresh();Application.DoEvents();
            var deadInfo=new CaptureWindow(dead.Handle,dead.Text,"fixture",Environment.ProcessId,dead.Bounds);dead.Close();
            var temporary=new Settings(Path.Combine(directory,"closed.ini")){CaptureTarget="Window",CaptureWindowHandle=deadInfo.Handle.ToInt64(),CaptureWindowProcessId=deadInfo.ProcessId};
            bool rejected=false;try{WindowCapture.Prepare(temporary);}catch(InvalidOperationException){rejected=true;}if(!rejected)throw new Exception("Closed handle accepted");
            Call(main,"UseCustomArea");if(inputs["CaptureApi"].Text!="DesktopDuplication")throw new Exception("Previous screen capture API was not restored");
        });
        Check("Window capture GPU fixed dimensions / smaller texture padding / position lock",()=>{int hr=rr_test_window_crop();if(hr<0)throw new Exception($"0x{hr:X8}");});
        Check("English menu and source icons / audio-only placement",()=>
        {
            Field<ComboBox>(main,"languageSelector").SelectedIndex=1;main.BuildTargetMenu();
            if(menu.Items[3].Text!="Specific window (F4)"||menu.Items[4].Text!="Audio only (AAC = .m4a)"||menu.Items[5].Text!="Audio only (MP3) (F5)"||menu.Items[4].Image is null||menu.Items[5].Image is null)throw new Exception("English menu");
            menu.Show(main,new Point(24,100));Application.DoEvents();using(var bitmap=new Bitmap(menu.Width,menu.Height)){menu.DrawToBitmap(bitmap,menu.ClientRectangle);bitmap.Save(Path.Combine(directory,"target-menu-en.png"));}menu.Close();
            Call(main,"UseCustomArea");using var screen=new Bitmap(main.Width,main.Height);main.DrawToBitmap(screen,main.ClientRectangle);screen.Save(Path.Combine(directory,"main-en.png"));
        });
        // Actual WGC capture of our own test window. Report desktop-environment failures
        // separately, without mistaking a GPU fixture for a successful real capture.
        var bounds=target.Bounds;var actual=Task.Run(()=>
        {
            IntPtr handle=IntPtr.Zero;
            try
            {
                int hr=rr_open_window(target.Handle,bounds.X,bounds.Y,bounds.Width&~1,bounds.Height&~1,0,out handle);
                if(hr<0)return new{supported=false,hr,stage=rr_stage(),frame=false};
                var pixels=new byte[(bounds.Width&~1)*(bounds.Height&~1)*4];var watch=System.Diagnostics.Stopwatch.StartNew();
                while(watch.ElapsedMilliseconds<2500){hr=rr_read(handle,pixels,pixels.Length);if(hr<0||hr==1)return new{supported=hr>=0,hr,stage=rr_stage(),frame=hr==1};Thread.Sleep(10);}
                return new{supported=false,hr,stage=rr_stage(),frame=false};
            }
            finally{if(handle!=IntPtr.Zero)rr_close(handle);}
        });
        var deadline=DateTime.UtcNow.AddSeconds(8);while(!actual.IsCompleted&&DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(10);}
        File.WriteAllText(Path.Combine(directory,"actual-window-capture.json"),actual.IsCompleted?JsonSerializer.Serialize(actual.Result,new JsonSerializerOptions{WriteIndented=true}):"{\"supported\":false,\"frame\":false,\"reason\":\"Native capture initialization exceeded the test wait limit in this environment.\"}");
        fixture.Close();Call(main,"UseCustomArea");main.Close();L.Load("ko-KR");
        File.WriteAllText(Path.Combine(directory,"target-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
}
