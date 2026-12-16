using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class DialogLayoutTests
{
    internal static void LoadTestWindows(MainForm form,ToolStripMenuItem parent,bool show=false)
    {
        var source=form.WindowMenuSource;
        try
        {
            form.WindowMenuSource=()=>Enumerable.Range(1,3).Select(i=>new CaptureWindow(0,"Test "+i,"Demo",i,new Rectangle(0,0,320,180))).ToList();
            if(show)parent.ShowDropDown();
            else typeof(MainForm).GetMethod("PopulateWindows",F)!.Invoke(form,[parent,false,false]);
            long limit=Environment.TickCount64+3000;
            while(parent.DropDownItems.Cast<ToolStripItem>().Count(i=>i.Tag is CaptureWindow)!=3)
            {
                if(Environment.TickCount64>=limit)throw new Exception("Window rows missing");
                Application.DoEvents();Thread.Sleep(5);
            }
        }
        finally{form.WindowMenuSource=source;}
    }
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,int message,IntPtr w,IntPtr l);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll")]static extern IntPtr GetDlgItem(IntPtr window,int id);
    static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,F)!.GetValue(o)!;
    static IEnumerable<Control> All(Control c)=>new[]{c}.Concat(c.Controls.Cast<Control>().SelectMany(All));
    static void Pump(int ms){long until=Environment.TickCount64+ms;while(Environment.TickCount64<until){Application.DoEvents();Thread.Sleep(5);}}
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        void Check(string name,Action action)
        {
            try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}
            File.WriteAllText(Path.Combine(root,"dialog-layout-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        }
        foreach(bool markdown in new[]{false,true})Check((markdown?"Markdown help":"Text notice")+" closes with Space while body has focus",()=>
        {
            using var dialog=markdown?HelpService.CreateHelpDialog("Help","**Title**\nText with a [link](https://example.com)"):HelpService.CreateTextDialog("Notice","Notice body");
            dialog.Show();var text=dialog.Controls.OfType<TextBoxBase>().Single();text.Focus();Pump(30);
            PostMessage(text.Handle,0x100,(IntPtr)Keys.Space,IntPtr.Zero);Pump(100);
            if(!dialog.IsDisposed&&dialog.Visible)throw new Exception("Space did not close the dialog");
        });
        Check("Program information leaves the main window and recording area usable",()=>
        {
            using var owner=new MainForm(new Settings(Path.Combine(root,"about.ini")),preview:true);
            owner.Show();
            var info=Field<Button>(owner,"infoButton");var area=Field<AreaForm>(owner,"area");
            area.Show();info.PerformClick();Pump(30);
            var dialog=owner.OwnedForms.Single(f=>f.Text==L.T("ui.109"));
            if(dialog.Modal||!owner.Enabled||!area.Enabled||!owner.IsFunctionKeySurface(dialog))throw new Exception("About blocks recorder input");
            info.PerformClick();
            if(owner.OwnedForms.Count(f=>f.Text==dialog.Text)!=1)throw new Exception("About opened twice");
            area.Activate();var before=area.CaptureArea.Location;
            PostMessage(area.Handle,0x100,(IntPtr)Keys.Right,IntPtr.Zero);
            PostMessage(area.Handle,0x101,(IntPtr)Keys.Right,IntPtr.Zero);Pump(80);
            if(area.CaptureArea.Location!=before+new Size(1,0)||!dialog.Visible)throw new Exception("Area arrow movement failed while About was open");
            dialog.Activate();var body=dialog.Controls.OfType<TextBox>().Single();body.Focus();
            PostMessage(body.Handle,0x100,(IntPtr)Keys.Space,IntPtr.Zero);Pump(80);
            if(!dialog.IsDisposed)throw new Exception("About did not close with Space");
            info.PerformClick();var reopened=owner.OwnedForms.Single(f=>f.Text==L.T("ui.109"));
            ((Button)reopened.CancelButton!).PerformClick();
            if(!reopened.IsDisposed)throw new Exception("About close button did not close the window");
            owner.Close();
        });
        Check("Shared application alert closes with Space",()=>
        {
            using var owner=new Form{ShowInTaskbar=false};owner.Show();
            HelpService.ShowText(owner,"Space alert test","Test alert");
            var dialog=owner.OwnedForms.Single();var body=dialog.Controls.OfType<TextBoxBase>().Single();body.Focus();
            PostMessage(body.Handle,0x100,(IntPtr)Keys.Space,IntPtr.Zero);Pump(100);
            if(!dialog.IsDisposed&&dialog.Visible)throw new Exception("Alert Space failed");
        });
        Check("Settings inputs and checkboxes keep normal Space behavior",()=>
        {
            using var f=new EncoderSettingsForm(new Settings(Path.Combine(root,"input.ini")));f.Show();var original=f.ExcludeMainWindow.Checked;
            f.ExcludeMainWindow.Focus();PostMessage(f.ExcludeMainWindow.Handle,0x100,(IntPtr)Keys.Space,IntPtr.Zero);PostMessage(f.ExcludeMainWindow.Handle,0x101,(IntPtr)Keys.Space,IntPtr.Zero);Pump(80);
            if(!f.Visible||f.ExcludeMainWindow.Checked==original)throw new Exception("Space consumed in settings");f.Close();
        });
        Check("Window-list font defaults, setting position, save/cancel and bounded INI values",()=>
        {
            var s=new Settings(Path.Combine(root,"font.ini"));if(s.WindowMenuFontPoints!=11)throw new Exception("Default");
            using(var f=new EncoderSettingsForm(s))
            {
                var panel=f.Pages[0];var row=f.Controls.Find("windowMenuFontRow",true).Single();
                if(panel.Controls.GetChildIndex(row)!=panel.Controls.GetChildIndex(f.ExcludeMainWindow.Parent!)+1)throw new Exception("Setting location");
                f.WindowMenuFontPoints.Value=18;f.Show();Application.DoEvents();using(var image=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(image,new(Point.Empty,f.Size));image.Save(Path.Combine(root,"window-font-setting.png"));}f.SaveValues();
            }
            if(s.WindowMenuFontPoints!=18||new Settings(s.ConfigPath).WindowMenuFontPoints!=18)throw new Exception("Roundtrip");
            using(var f=new EncoderSettingsForm(s)){f.WindowMenuFontPoints.Value=24;f.Close();}if(s.WindowMenuFontPoints!=18)throw new Exception("Cancel changed font");
            File.WriteAllText(Path.Combine(root,"clamp.ini"),"[Recorder]\nWindowMenuFontPoints=999\n");if(new Settings(Path.Combine(root,"clamp.ini")).WindowMenuFontPoints!=48)throw new Exception("Upper bound");
        });
        Check("Font applies only to Specific window items; 6/18/48pt menu heights fit",()=>
        {
            var s=new Settings(Path.Combine(root,"menu.ini"));using var f=new MainForm(s,preview:true);f.Show();
            foreach(int points in new[]{6,18,48})
            {
                s.WindowMenuFontPoints=points;f.BuildTargetMenu();var menu=Field<ContextMenuStrip>(f,"targetMenu");
                var parent=menu.Items.OfType<ToolStripMenuItem>().Single(i=>i.Tag?.ToString()=="Window");
                menu.Show(f,new Point(20,20));LoadTestWindows(f,parent,true);Pump(20);
                foreach(var child in parent.DropDownItems.OfType<ToolStripMenuItem>())if(child.Font.SizeInPoints!=points||child.Font.Bold||child.Height<TextRenderer.MeasureText(child.Text,child.Font).Height)throw new Exception("Window font/height");
                if(menu.Items.OfType<ToolStripMenuItem>().Any(i=>i.Font.SizeInPoints!=11||!i.Font.Bold))throw new Exception("Main font changed");
                var displays=menu.Items.OfType<ToolStripMenuItem>().Single(i=>i.Tag?.ToString()=="Display");if(displays.DropDownItems.OfType<ToolStripMenuItem>().Any(i=>i.Font.SizeInPoints!=11||i.Font.Bold))throw new Exception("Display font changed");
                menu.Close();
            }
            f.Close();
        });
        Check("FPS and fixed-FPS row immediately precedes keyframes; quality and QP move up",()=>
        {
            using var f=new MainForm(new Settings(Path.Combine(root,"order.ini")),preview:true);f.Show();var inputs=Field<Dictionary<string,Control>>(f,"inputs");var panel=Field<FlowLayoutPanel>(f,"panel");
            int Index(string key){Control row=inputs[key];while(row.Parent!=panel)row=row.Parent!;return panel.Controls.GetChildIndex(row);}
            if(Index("Quality")+1!=Index("QpMode")||Index("QpMode")+1!=Index("Fps")||Index("Fps")+1!=Index("KeyframeInterval")||inputs["FixedFps"].Parent!=inputs["Fps"].Parent)throw new Exception("Order");
            panel.ScrollControlIntoView(inputs["KeyframeInterval"].Parent!);Pump(20);using var image=new Bitmap(f.Width,f.Height);f.DrawToBitmap(image,new(Point.Empty,f.Size));image.Save(Path.Combine(root,"fps-order.png"));f.Close();
        });
    }
}
