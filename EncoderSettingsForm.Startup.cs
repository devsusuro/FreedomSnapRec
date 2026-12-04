namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    internal readonly CheckBox WindowsStartupBox=new(){AutoSize=true};
    internal WindowsStartup StartupRegistration=null!;
    readonly System.Windows.Forms.Timer startupStateTimer=new(){Interval=1000};
    bool syncingStartup,startupEdited,observedStartup;
    void InitializeWindowsStartup(FlowLayoutPanel panel)
    {
        StartupRegistration=new(settings.ConfigPath);WindowsStartupBox.Text=L.T("startup.windows");
        var row=new FlowLayoutPanel{Name="windowsStartupRow",AutoSize=true,WrapContents=false,Margin=new Padding(3,3,3,14)};row.Controls.Add(WindowsStartupBox);help.Add(row,"windows_startup",L.T("startup.windows"),L.T("startup.help"));panel.Controls.Add(row);panel.Controls.SetChildIndex(row,0);
        SyncStartupCheck();WindowsStartupBox.CheckedChanged+=(_,_)=>{if(!syncingStartup)startupEdited=WindowsStartupBox.Checked!=observedStartup;};
        startupStateTimer.Tick+=(_,_)=>{if(Visible&&Tabs.SelectedTab==OtherPage)SyncStartupCheck();};Shown+=(_,_)=>{SyncStartupCheck();startupStateTimer.Start();};Activated+=(_,_)=>SyncStartupCheck();Tabs.SelectedIndexChanged+=(_,_)=>{if(Tabs.SelectedTab==OtherPage)SyncStartupCheck();};Disposed+=(_,_)=>startupStateTimer.Dispose();
        if(Visible)startupStateTimer.Start();
    }
    internal void SyncStartupCheck()
    {
        if(IsDisposed||StartupRegistration is null)return;
        try
        {
            bool actual=StartupRegistration.IsEnabled();if(actual!=observedStartup){observedStartup=actual;startupEdited=false;}
            if(!startupEdited){syncingStartup=true;try{WindowsStartupBox.Checked=actual;}finally{syncingStartup=false;}}
        }
        catch(Exception e)when(e is System.Security.SecurityException or UnauthorizedAccessException or IOException){System.Diagnostics.Debug.WriteLine(e);}
    }
    Action? ApplyStartupPreference()
    {
        if(!startupEdited)return null;var restore=StartupRegistration.CaptureRestore();
        try{StartupRegistration.SetEnabled(WindowsStartupBox.Checked);observedStartup=StartupRegistration.IsEnabled();startupEdited=false;return ()=>{restore();SyncStartupCheck();};}
        catch{restore();throw;}
    }
}
