using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class DrawingImprovementTests
{
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,F)!.GetValue(o)!;
    static object? Call(object o,string name,params object[] args)=>o.GetType().GetMethod(name,F)!.Invoke(o,args);
    [DllImport("user32.dll")]static extern bool GetWindowDisplayAffinity(IntPtr h,out uint mode);
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point point);
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);var results=new List<object>();L.Load("ko-KR");
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"drawing-improvement-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name)=>new(Path.Combine(root,name+".ini")){WebcamPreviewKey="",MousePreviewKey="",StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",DrawingEnabled=true};
        Check("Default F7/F8 migration, persistence and custom shortcut preservation",()=>
        {
            var s=Config("defaults");if(s.LocalTextOverlayToggleKey!="F7"||s.LocalDrawingToggleKey!="F8"||s.DrawingToggleKey!="")throw new Exception("Defaults");s.DrawingToggleKey="Ctrl+Alt+D";s.LocalTextOverlayToggleKey="F6";s.Save();var read=new Settings(s.ConfigPath);if(read.LocalTextOverlayToggleKey!="F6"||read.DrawingToggleKey!="Ctrl+Alt+D"||read.LocalDrawingToggleKey!="F8")throw new Exception("Roundtrip");
            File.WriteAllText(Path.Combine(root,"legacy.ini"),"[Settings]\nLocalTextOverlayToggleKey=F8\n");var legacy=new Settings(Path.Combine(root,"legacy.ini"));if(legacy.LocalTextOverlayToggleKey!="F7"||legacy.LocalDrawingToggleKey!="F8")throw new Exception("Legacy defaults migration");
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": shared drawing global box, F7/F8 actions, help and independent mouse display",()=>
        {
            L.Load(code);var s=Config(code);using var main=new MainForm(s,preview:true);main.ShowInTaskbar=false;main.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(main,"inputs");var box=(HotkeyBox)inputs["DrawingToggleKey"];var parent=box.Parent;if(parent is null||inputs.ContainsKey("TextPreviewKey"))throw new Exception("Main rows");
            if(parent.Top<=inputs["MousePreviewKey"].Parent!.Top||inputs["WebcamPreviewKey"].Parent!.Controls.OfType<Button>().Count()!=2)throw new Exception("Position/help");
            using(var dialog=main.CreateTargetShortcutDialog()){dialog.Show(main);Application.DoEvents();if(box.FindForm()!=dialog)throw new Exception("Not shared");main.ShortcutNotice=_=>{};main.CommitShortcut("DrawingToggleKey","Ctrl+Alt+F8");if(box.Value!="Ctrl+Alt+F8")throw new Exception("Shared value");dialog.Close();}if(box.Parent!=parent||box.Value!=s.DrawingToggleKey)throw new Exception("Main box restoration");
            bool before=s.DrawingEnabled;if(!main.HandleFunctionKey(Keys.F8)||s.DrawingEnabled==before)throw new Exception("F8 drawing");bool text=s.TextOverlayEnabled;if(!main.HandleFunctionKey(Keys.F7)||s.TextOverlayEnabled==text)throw new Exception("F7 text");
            s.WebcamShowPreview=false;s.TextOverlayShowPreview=true;bool mouse=s.MouseShowEffects;Call(main,"ToggleWebcamLivePreview");if(!s.WebcamShowPreview||!s.TextOverlayShowPreview||s.MouseShowEffects!=mouse)throw new Exception("Unified display");Call(main,"ToggleWebcamLivePreview");if(s.WebcamShowPreview||s.TextOverlayShowPreview||s.MouseShowEffects!=mouse)throw new Exception("Independent mouse");
            var ids=new List<int>();main.RegisterHotkey=(_,id,_,_)=>{ids.Add(id);return true;};main.HotkeyFailureNotice=_=>{};typeof(MainForm).GetField("preview",F)!.SetValue(main,false);s.WebcamPreviewKey="Ctrl+Alt+F17";Call(main,"RegisterKeys");if(!ids.Contains(19)||!ids.Contains(23)||ids.Contains(22))throw new Exception("Registration routing");typeof(MainForm).GetField("preview",F)!.SetValue(main,true);Field<List<int>>(main,"hotkeys").Clear();main.Close();
        });
        Check("Menus and combined options suspend drawing immediately and survive timer updates",()=>
        {
            L.Load("ko-KR");using var main=new MainForm(Config("menus"),preview:true);var c=Field<DrawingController>(main,"drawingController");var capture=new Rectangle(120,130,600,448);c.Select(DrawingTool.Pencil);c.Update(capture,true);Application.DoEvents();
            using var host=new Form{StartPosition=FormStartPosition.Manual,Bounds=new(200,200,100,100),TopMost=true,ShowInTaskbar=false};var button=new Button{Dock=DockStyle.Fill};host.Controls.Add(button);host.Show();c.Update(capture,true);Application.DoEvents();
            var menu=c.Toolbar.Buttons[DrawingTool.Number].ContextMenuStrip!;menu.Show(new Point(250,250));Application.DoEvents();c.Update(capture,true);if(c.Input.Visible||!c.InputSuspended||!menu.Visible||!c.Toolbar.Enabled)throw new Exception("Menu did not suspend input");var p=new Point(menu.Left+20,menu.Top+15);if(WindowFromPoint(p)!=menu.Handle)throw new Exception("Menu input intercepted");menu.Close();Application.DoEvents();c.Update(capture,true);if(c.InputSuspended||!c.Input.Visible)throw new Exception("Menu restore");
            Call(c.Toolbar,"ShowValue",DrawingTool.Width);Application.DoEvents();c.Update(capture,true);var popup=c.Toolbar.ValuePopup!;if(!popup.Visible||c.Input.Visible||c.Toolbar.Buttons.ContainsKey(DrawingTool.Transparency))throw new Exception("Combined options");var panel=popup.Items.OfType<ToolStripControlHost>().Single().Control;var values=panel.Controls.OfType<NumericUpDown>().ToArray();if(values.Length!=2)throw new Exception("Missing options");values[0].Value=9;values[1].Value=45;popup.Close();Application.DoEvents();c.Select(DrawingTool.Brush);c.Select(DrawingTool.Pencil);if(c.Style.Width!=9||c.Style.Transparency!=45||c.InputSuspended)throw new Exception("Per-tool options or restore");c.Update(capture,false);host.Close();
        });
        Check("Inline text Ctrl+Enter, external clicks, empty and Escape; capture exclusion and no draft recording",()=>
        {
            using var main=new MainForm(Config("inline"),preview:true);var c=Field<DrawingController>(main,"drawingController");var capture=new Rectangle(100,100,600,448);c.Select(DrawingTool.Text);c.Update(capture,true);c.EditText(new Point(160,160),capture);var editor=c.TextEditor!;Application.DoEvents();
            if(!GetWindowDisplayAffinity(editor.Handle,out uint mode)||mode!=0x11||c.Input.Visible||!c.InputSuspended)throw new Exception("Draft input/exclusion");editor.Editor.Text="Hello\r\nWorld";if(c.Document.Snapshot.Items.Length!=0)throw new Exception("Draft recorded");var m=Message.Create(editor.Handle,0x100,IntPtr.Zero,IntPtr.Zero);Call(editor,"ProcessCmdKey",m,Keys.Control|Keys.Enter);Application.DoEvents();if(c.TextEditor is not null||c.InputSuspended||c.Document.Snapshot.Items.Single().Text!="Hello\nWorld")throw new Exception("Ctrl+Enter commit");
            c.EditText(new(180,180),capture);editor=c.TextEditor!;editor.Editor.Text="Outside";using var other=new Button();var outside=Message.Create(other.Handle,0x201,IntPtr.Zero,IntPtr.Zero);editor.PreFilterMessage(ref outside);if(c.Document.Snapshot.Items.Length!=2)throw new Exception("Outside commit");c.EditText(new(200,200),capture);c.TextEditor!.Finish();if(c.Document.Snapshot.Items.Length!=2)throw new Exception("Empty item");c.EditText(new(200,200),capture);editor=c.TextEditor!;editor.Editor.Text="Cancel";Call(editor,"ProcessCmdKey",m,Keys.Escape);if(c.Document.Snapshot.Items.Length!=2||c.InputSuspended)throw new Exception("Escape");c.Update(capture,false);
        });
        Check("Toolbar title-bar alignment, new thick glyphs and settings tab",()=>
        {
            var work=new Rectangle(-1920,0,3840,1080);var capture=new Rectangle(-1700,150,600,448);if(DrawingController.ToolbarBounds(capture,work,44,503).Top!=116)throw new Exception("Outside top");if(DrawingController.ToolbarBounds(new(0,150,1920,448),new(0,0,1920,1080),44,503).Top!=150)throw new Exception("Inside top changed");
            using var image=new Bitmap(180,60);using(var g=Graphics.FromImage(image)){g.Clear(Color.LightGray);g.ScaleTransform(2,2);DrawingToolButton.Glyph(g,DrawingTool.Pencil,Color.Black);g.TranslateTransform(30,0);DrawingToolButton.Glyph(g,DrawingTool.Brush,Color.Black);g.TranslateTransform(30,0);SourceToggle.DrawGlyph(g,"Drawing",Color.Black);}image.Save(Path.Combine(root,"drawing-glyphs.png"));
            using var settings=new EncoderSettingsForm(Config("tabs"));if(settings.textPage!.Text!=L.T("tabs.text")||settings.TextPreviewKey.Parent is not null||settings.Tabs.TabPages.Cast<TabPage>().Any(p=>p.Name.Contains("drawing",StringComparison.OrdinalIgnoreCase)))throw new Exception("Tabs");
        });
    }
}
