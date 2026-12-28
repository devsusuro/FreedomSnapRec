namespace FreedomSnapRec;
public sealed partial class MainForm
{
    const int RegionCropShortcutId=28;
    const int SharedOverlayPreviewShortcutId=35;
    const int NoRecordingShortcutId=36;
    const int AudioFlacShortcutId=37;
    bool recordingKeysSuppressed;
    static readonly string[] GlobalShortcutKeys=new[]{"StartKey","PauseKey","HideKey","ScreenshotKey","RegionScreenshotKey","ClientScreenshotKey","ActiveWindowScreenshotKey"}.Concat(TargetShortcutKeys).Concat(new[]{"WebcamPreviewKey","MousePreviewKey","RegionCropScreenshotKey","DirectXScreenshotKey","FullScreenScreenshotKey"}).ToArray();
    readonly Dictionary<string,string> startupHotkeyFailures=new();
    bool initialKeysRegistered;
    internal Func<IntPtr,int,uint,uint,bool> RegisterHotkey=Native.RegisterHotKey;
    internal Action<string>? HotkeyFailureNotice;
    bool clearingShortcutFocus;
    HotkeyBox? shortcutCaptureOwner;
    bool UpdateShortcutCapture(HotkeyBox box,bool active)
    {
        if(clearingShortcutFocus||(!active&&shortcutCaptureOwner!=box))return false;
        shortcutCaptureOwner=active?box:null;
        capturingKey=active;
        if(active)
        {
            SuspendObservedKeys();
            foreach(var id in hotkeys)Native.UnregisterHotKey(Handle,id);
            hotkeys.Clear();
        }
        return true;
    }
    void ResetShortcutInputFocus(Form owner)
    {
        clearingShortcutFocus=true;
        try
        {
            foreach(var box in inputs.Values.OfType<HotkeyBox>())box.StopCapture();
            if(shortcutCaptureOwner is null||inputs.Values.Contains(shortcutCaptureOwner))
            {
                shortcutCaptureOwner=null;
                capturingKey=false;
            }
            if(owner.IsDisposed)return;
            owner.ActiveControl=null;
            if(owner.CancelButton is Control close&&close.CanFocus)close.Focus();
            else if(record.CanFocus)record.Focus();
        }
        finally{clearingShortcutFocus=false;}
    }
    void ShowHotkeyNotice(string title,string message)=>ShowNotification(title,message);
    static int ShortcutId(string key,int i)=>key switch{"NoRecordingKey"=>NoRecordingShortcutId,"WebcamPreviewKey"=>19,"MousePreviewKey"=>20,"DrawingToggleKey"=>23,"AudioOpusKey"=>24,"AudioWavKey"=>25,"AudioFlacKey"=>AudioFlacShortcutId,"WindowClientMenuKey"=>26,"FpsDisplayKey"=>27,"GameWindowMenuKey"=>29,"PointerDisplayKey"=>32,"ActiveWindowTargetKey"=>33,"ActiveWindowClientTargetKey"=>34,"TextOverlayToggleKey"=>21,"FullScreenScreenshotKey"=>FullScreenScreenshotShortcutId,"DirectXScreenshotKey"=>DirectXScreenshotShortcutId,"RegionCropScreenshotKey"=>RegionCropShortcutId,_=>i+1};
    void RegisterKeys()
    {
        if(closingMain||Disposing||IsDisposed)return;
        recordingKeysSuppressed=NoRecording;
        string BindingValue(string key)=>NoRecording&&(key is "StartKey" or "PauseKey" or "ScreenshotKey")?"":GetShortcut(key);
        SuspendObservedKeys();RefreshEffectiveDrawingClearShortcut();screenshot.RefreshHint(settings.ScreenshotKey);RefreshAreaToggleHint();
        recordHint.SetToolTip(record,L.T(session?.Active==true?"record.stopHint":"record.startHint")+"\n"+ShortcutHints.Global(settings.StartKey));
        if(inputs.TryGetValue("Drawing",out var draw)&&draw is SourceToggle toggle)toggle.RefreshLanguage();RefreshAreaCaptionActions();
        foreach(var id in hotkeys)Native.UnregisterHotKey(Handle,id);hotkeys.Clear();
        if(capturingKey||preview)return;
        bool sharePreview=ShareOverlayPreviewShortcut(settings.WebcamPreviewKey,settings.MousePreviewKey);
        int BindingId(string key,int index)=>sharePreview&&IsOverlayPreviewShortcut(key)?SharedOverlayPreviewShortcutId:ShortcutId(key,index);
        if(settings.AllowOverlappingHotkeys)
        {
            if(!EnsureKeyObserver())return;var bindings=new List<GlobalKeyObserver.Binding>();
            for(int i=0;i<GlobalShortcutKeys.Length;i++)
            {
                string field=GlobalShortcutKeys[i];var box=(HotkeyBox)inputs[field];
                try
                {
                    string value=BindingValue(field);
                    if(!string.IsNullOrWhiteSpace(value)&&!(sharePreview&&field=="MousePreviewKey"))
                    {
                        var parsed=Native.ParseKey(value);
                        bindings.Add(new(parsed.Mod,parsed.Key,BindingId(field,i)));
                    }
                    box.SetRegistrationFailure(false);
                }
                catch(ArgumentException){box.SetRegistrationFailure(true);}
            }
            startupHotkeyFailures.Clear();initialKeysRegistered=true;keyObserver!.Configure(bindings,keyEpoch,settings.PassGlobalHotkeys);RefreshDrawingEscape();return;
        }
        bool startup=!initialKeysRegistered;initialKeysRegistered=true;var failures=new List<string>();var passingBindings=new List<GlobalKeyObserver.Binding>();
        bool sharedRegistered=false;
        for(int i=0;i<GlobalShortcutKeys.Length;i++)
        {
            string key=GlobalShortcutKeys[i],value=BindingValue(key);var box=(HotkeyBox)inputs[key];
            if(string.IsNullOrWhiteSpace(value)){startupHotkeyFailures.Remove(key);box.SetRegistrationFailure(false);continue;}
            int id=BindingId(key,i);
            bool reuseRegistration=sharePreview&&key=="MousePreviewKey";
            bool registered=false;
            if(reuseRegistration)registered=sharedRegistered;
            else
            {
                try{var parsed=Native.ParseKey(value);registered=RegisterHotkey(Handle,id,parsed.Mod,parsed.Key);}catch{}
                if(id==SharedOverlayPreviewShortcutId)sharedRegistered=registered;
            }
            box.SetRegistrationFailure(!registered);
            if(registered)
            {
                if(!reuseRegistration)
                {
                    if(settings.PassGlobalHotkeys){Native.UnregisterHotKey(Handle,id);var parsed=Native.ParseKey(value);passingBindings.Add(new(parsed.Mod,parsed.Key,id));}
                    else hotkeys.Add(id);
                }
                startupHotkeyFailures.Remove(key);continue;
            }
            if(startup){startupHotkeyFailures[key]=value;failures.Add(ShortcutLabel(key)+": "+value);}
            else if(!startupHotkeyFailures.TryGetValue(key,out var original)||original!=value)failures.Add(ShortcutLabel(key)+": "+value);
        }

        if(settings.PassGlobalHotkeys&&EnsureKeyObserver())keyObserver!.Configure(passingBindings,keyEpoch,true);
        RefreshDrawingEscape();if(failures.Count==0)return;
        string message=L.T("hotkeys.registrationFailure")+string.Join(Environment.NewLine,failures.Select(item=>"- "+item));
        if(HotkeyFailureNotice is {} notice)notice(message);else ShowHotkeyNotice(L.T("ui.105"),message);
    }
}
