namespace FreedomSnapRec;
public sealed partial class MainForm
{
    bool startupAreaDeferred;
    NotifyIcon? trayIcon;
    ContextMenuStrip? trayMenu;
    bool restoringFromTray;
    void InitializeStartMinimized(Panel row)
    {
        var check=new CheckBox{Text=L.T("window.startMinimized").ReplaceLineEndings(" "),AutoSize=true,TextAlign=ContentAlignment.MiddleLeft,Location=new Point(199,0),Checked=settings.StartMinimized};
        inputs["StartMinimized"]=check;row.Controls.Add(check);
        check.CheckedChanged+=(s,e)=>{settings.StartMinimized=check.Checked;MarkSettingsChanged();};
        var tray=new CheckBox{Text=L.T("window.minimizeToTray"),AutoSize=true,TextAlign=ContentAlignment.MiddleLeft,Checked=settings.MinimizeToTray};
        inputs["MinimizeToTray"]=tray;row.Controls.Add(tray);
        tray.CheckedChanged+=(_,_)=>{settings.MinimizeToTray=tray.Checked;MarkSettingsChanged();};
        Resize+=(_,_)=>Try(MinimizeMainToTray);
        Shown+=(_,_)=>BeginInvoke(new Action(()=>Try(MinimizeMainToTray)));
        Disposed+=(_,_)=>{trayIcon?.Dispose();trayMenu?.Dispose();};
        var top=new CheckBox{Text=L.T("window.alwaysOnTop"),AutoSize=true,TextAlign=ContentAlignment.MiddleLeft,Checked=settings.AlwaysOnTop};inputs["AlwaysOnTop"]=top;row.Controls.Add(top);TopMost=settings.AlwaysOnTop;
        bool changing=false;top.CheckedChanged+=(_,_)=>{if(changing)return;bool previous=settings.AlwaysOnTop;Try(()=>{try{TopMost=top.Checked;settings.AlwaysOnTop=top.Checked;MarkSettingsChanged();}catch{changing=true;try{top.Checked=previous;TopMost=previous;settings.AlwaysOnTop=previous;}finally{changing=false;}throw;}});};

    }
    void MinimizeMainToTray()
    {
        if(!settings.MinimizeToTray||!Visible||WindowState!=FormWindowState.Minimized||closingMain||restoringFromTray)return;
        if(trayIcon is null)
        {
            trayMenu=new ContextMenuStrip();
            trayMenu.Items.Add(L.T("window.restoreFromTray"),null,(_,_)=>RestoreMainFromTray());
            trayMenu.Items.Add(L.T("window.exitFromTray"),null,(_,_)=>{RestoreMainFromTray();Close();});
            trayIcon=new NotifyIcon{Icon=Icon??SystemIcons.Application,Text="FreedomSnapRec",ContextMenuStrip=trayMenu};
            trayIcon.MouseClick+=(_,e)=>{if(e.Button==MouseButtons.Left)RestoreMainFromTray();};
        }
        trayMenu!.Items[0].Text=L.T("window.restoreFromTray");
        trayMenu.Items[1].Text=L.T("window.exitFromTray");
        trayIcon.Visible=true;
        Hide();
    }
    void RestoreMainFromTray()
    {
        restoringFromTray=true;
        try
        {
            Show();
            WindowState=FormWindowState.Normal;
            if(startupAreaDeferred){startupAreaDeferred=false;UpdateAreaVisibility();}
            Activate();
            trayIcon!.Visible=false;
        }
        finally{restoringFromTray=false;}
    }
    void ApplyStartupMinimized()
    {
        if(!settings.StartMinimized)return;
        startupAreaDeferred=true;
        Resize+=(s,e)=>
        {
            if(startupAreaDeferred&&Visible&&WindowState!=FormWindowState.Minimized)
            {startupAreaDeferred=false;UpdateAreaVisibility();}
        };
        WindowState=FormWindowState.Minimized;
    }
    void AlignRecordingFormatRows()
    {
        var row=(FlowLayoutPanel)inputs["Container"].Parent!;
        row.WrapContents=false;
        row.Controls.OfType<Label>().Single().Width=100;
        inputs["Codec"].Parent!.Controls.OfType<Label>().Single().Width=100;
        // Keep the AMD AV1 warning readable without changing the canonical codec value.
        ((ComboBox)inputs["Codec"]).Width=420;
        ((ComboBox)inputs["Codec"]).DropDownWidth=460;
    }
}
