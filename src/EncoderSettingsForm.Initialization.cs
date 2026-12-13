namespace FreedomSnapRec;

internal sealed partial class EncoderSettingsForm
{
    readonly Queue<Action> pendingSettingsSections=new();
    readonly System.Windows.Forms.Timer settingsBuildTimer=new(){Interval=15};
    bool buildingSettings,settingsReady,screenshotSettingsReady;
    internal event Action? SettingsContentReady;
    internal event Action? SettingsControlsAdded;
    internal event Action<Exception>? SettingsInitializationFailed;
    internal Exception? SettingsInitializationError;
    internal bool SettingsReady=>settingsReady;

    void QueueSettingsSection(Action build)=>pendingSettingsSections.Enqueue(build);
    void BuildSettingsSection()
    {
        if(buildingSettings||IsDisposed||pendingSettingsSections.Count==0)return;
        buildingSettings=true;SuspendLayout();Tabs.SuspendLayout();
        try{pendingSettingsSections.Dequeue()();}
        catch(Exception error)
        {
            settingsBuildTimer.Stop();pendingSettingsSections.Clear();SettingsInitializationError=error;Save.Enabled=false;
            Tabs.Enabled=false;settingsSearchBox.Enabled=false;
            SettingsInitializationFailed?.Invoke(error);return;
        }
        finally{Tabs.ResumeLayout(true);ResumeLayout(true);buildingSettings=false;}
        SettingsControlsAdded?.Invoke();
        if(pendingSettingsSections.Count==0)
        {
            settingsBuildTimer.Stop();settingsReady=true;RefreshEstimate();SettingsContentReady?.Invoke();
            if(Visible){_ = WebcamTabChanged();RevealMainForThemePreview();}
        }
    }
    internal void EnsureSettingsReady()
    {
        if(buildingSettings)return;
        while(pendingSettingsSections.Count>0&&!IsDisposed)BuildSettingsSection();
        if(SettingsInitializationError is {} error)throw new InvalidOperationException("Settings initialization failed",error);
    }
    void CompleteSettingsFromUi()
    {
        try{EnsureSettingsReady();}
        catch(InvalidOperationException)when(SettingsInitializationError is not null){/* Already reported to the owner. */}
    }
    void StartSettingsSections(bool defer)
    {
        settingsBuildTimer.Tick+=(_,_)=>BuildSettingsSection();
        Disposed+=(_,_)=>settingsBuildTimer.Dispose();
        if(!defer){EnsureSettingsReady();return;}
        Save.Enabled=false;
        Shown+=(_,_)=>PrepareSelectedSettingsTab();
        Tabs.SelectedIndexChanged+=(_,_)=>
        {
            if(!Visible||settingsReady||buildingSettings)return;
            PrepareSelectedSettingsTab();
        };
    }
    void PrepareSelectedSettingsTab()
    {
        if(Tabs.SelectedIndex==1&&!screenshotSettingsReady)BuildSettingsSection();
        if(SettingsInitializationError is not null||settingsReady||IsDisposed)return;
        if(Tabs.SelectedIndex is 0 or 1)settingsBuildTimer.Start();
        else CompleteSettingsFromUi();
    }
    void DisposeSettingsPreparation()
    {
        settingsBuildTimer.Stop();pendingSettingsSections.Clear();startupStateTimer.Dispose();
        // Closing before all sections exist leaves some field-owned controls unattached.
        foreach(var field in typeof(EncoderSettingsForm).GetFields(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic))
            if(typeof(Control).IsAssignableFrom(field.FieldType)&&field.GetValue(this) is Control {Parent:null,IsDisposed:false} control)
                control.Dispose();
    }
}
