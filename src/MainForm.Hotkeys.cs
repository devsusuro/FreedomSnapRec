namespace FreedomSnapRec;
public sealed partial class MainForm
{
    internal static readonly string[] ExtraShortcutKeys={"RegionScreenshotKey","RegionCropScreenshotKey","DirectXScreenshotKey","FullScreenScreenshotKey","ActiveWindowScreenshotKey","ClientScreenshotKey","CaptureLockXKey","CaptureLockYKey","CaptureCopyKey"};
    static readonly string[] MainShortcutKeys={"StartKey","ScreenshotKey","PauseKey","HideKey","RegionScreenshotKey","RegionCropScreenshotKey","DirectXScreenshotKey","FullScreenScreenshotKey","ActiveWindowScreenshotKey","ClientScreenshotKey","CaptureLockXKey","CaptureLockYKey","CaptureCopyKey","WebcamPreviewKey","MousePreviewKey","MenuKey","MinimizeKey","CaptionPositionKey","CompactKey","DrawingClearKey"};
    internal static readonly string[] AllShortcutKeys=MainShortcutKeys.Concat(TargetShortcutKeys).Concat(LocalTargetShortcutKeys).ToArray();
    internal Action<string>? ShortcutNotice;
    string? pendingShortcutNotice;
    string ShortcutBaseLabel(string key)=>L.T(key switch{"DrawingClearKey"=>"draw.clearKey","MenuKey"=>"menu.localKey","MinimizeKey"=>"window.minimizeKey","CaptionPositionKey"=>"area.positionKey","CompactKey"=>"compact.localKey","TextPreviewKey"=>"text.previewKey","DrawingToggleKey"=>"targetKeys.drawing","TextOverlayToggleKey"=>"targetKeys.text","WebcamPreviewKey"=>"webcam.previewKey","MousePreviewKey"=>"mouse.previewKey","NoRecordingKey"=>"targetKeys.noRecording","SelectAreaKey"=>"hotkeys.selectArea","RectangleAreaKey"=>"targetKeys.rectangle","DisplayMenuKey"=>"targetKeys.display","WindowMenuKey"=>"targetKeys.window","AudioMp3Key"=>"targetKeys.mp3","AudioM4aKey"=>"targetKeys.m4a","AudioOpusKey"=>"targetKeys.opus","AudioWavKey"=>"targetKeys.wav","AudioFlacKey"=>"targetKeys.flac","WindowClientMenuKey"=>"targetKeys.windowClient","GameWindowMenuKey"=>"targetKeys.gameWindow","PointerDisplayKey"=>"targetKeys.pointerDisplay","ActiveWindowTargetKey"=>"targetKeys.activeWindow","ActiveWindowClientTargetKey"=>"targetKeys.activeWindowClient","FpsDisplayKey"=>"targetKeys.fps","WebcamOnlyKey"=>"targetKeys.webcamOnly","SystemAudioToggleKey"=>"targetKeys.system","MicrophoneToggleKey"=>"targetKeys.microphone","WebcamToggleKey"=>"targetKeys.webcam","CursorToggleKey"=>"targetKeys.cursor","StartKey"=>"ui.055","ScreenshotKey"=>"screenshot.hotkey","PauseKey"=>"ui.056","HideKey"=>"ui.057","RegionScreenshotKey"=>"picker.regionKey","RegionCropScreenshotKey"=>"picker.regionCropKey","FullScreenScreenshotKey"=>"screenshot.fullScreenKey","DirectXScreenshotKey"=>"screenshot.dxKey","ActiveWindowScreenshotKey"=>"picker.activeWindowKey","ClientScreenshotKey"=>"picker.clientKey","CaptureLockXKey"=>"picker.lockXKey","CaptureLockYKey"=>"picker.lockYKey",_=>"picker.copyKey"});
    string ShortcutLabel(string key)
    {
        int local=Array.IndexOf(LocalTargetShortcutKeys,key);
        if(local>=0)return L.T("targetKeys.scopedLocal",ShortcutBaseLabel(TargetShortcutKeys[local]));
        return Array.IndexOf(TargetShortcutKeys,key)>=0?L.T("targetKeys.scopedGlobal",ShortcutBaseLabel(key)):ShortcutBaseLabel(key);
    }
    string GetShortcut(string key)=>ReadShortcut(settings,key);
    static string ReadShortcut(Settings settings,string key)=>(string)typeof(Settings).GetField(key)!.GetValue(settings)!;
    internal static Dictionary<string,string> SnapshotShortcuts(Settings settings)
        =>AllShortcutKeys.ToDictionary(key=>key,key=>ReadShortcut(settings,key));
    static bool IsOverlayPreviewShortcut(string key)=>key is "WebcamPreviewKey" or "MousePreviewKey";
    static bool CanShareShortcutAssignment(string first,string second)=>IsOverlayPreviewShortcut(first)&&IsOverlayPreviewShortcut(second);
    internal static bool ShareOverlayPreviewShortcut(string webcamKey,string mouseKey)
    {
        if(string.IsNullOrWhiteSpace(webcamKey)||string.IsNullOrWhiteSpace(mouseKey))return false;
        try{return Native.ParseKey(webcamKey)==Native.ParseKey(mouseKey);}
        catch(ArgumentException){return false;}
    }
    internal static IEnumerable<string> ShortcutConflicts(IReadOnlyDictionary<string,string> assignments,string key,string value)
    {
        if(string.IsNullOrWhiteSpace(value))yield break;
        var parsed=Native.ParseKey(value);
        foreach(var (other,shortcut) in assignments)
        {
            if(other==key||string.IsNullOrWhiteSpace(shortcut)||CanShareShortcutAssignment(key,other))continue;
            (uint Mod,uint Key) otherKey;
            try{otherKey=Native.ParseKey(shortcut);}catch(ArgumentException){continue;}
            if(otherKey==parsed)yield return other;
        }
    }
    void ValidateRecordingShortcutAssignments()
    {
        var owners=new Dictionary<(uint Mod,uint Key),string>();
        foreach(string field in GlobalShortcutKeys.Concat(LocalTargetShortcutKeys))
        {
            string value=GetShortcut(field);
            if(string.IsNullOrWhiteSpace(value))continue;
            var key=Native.ParseKey(value);
            if(!owners.TryAdd(key,field)&&!CanShareShortcutAssignment(owners[key],field))
                throw new InvalidOperationException(L.T("ui.095"));
        }
    }
    void QueueShortcutConflict(string[] fields,string[]? draftFields=null)
    {
        pendingDisplacedShortcut=fields.FirstOrDefault()??draftFields?.FirstOrDefault();
        if(pendingDisplacedShortcut is null)return;
        var sections=new List<string>();
        if(fields.Length>0)sections.Add(L.T("hotkeys.replaced","",string.Join(", ",fields.Select(ShortcutLabel))));
        if(draftFields is {Length:>0})sections.Add(L.T("hotkeys.draftConflict",string.Join(", ",draftFields.Select(ShortcutLabel))));
        pendingShortcutNotice=string.Join("\n\n",sections);
        SetStatus(pendingShortcutNotice,showDialog:false,passive:true);
    }
    void SetShortcut(string key,string value)=>typeof(Settings).GetField(key)!.SetValue(settings,value);
    void ClearShortcutGroup(IEnumerable<string> keys)
    {
        if(TargetBusy||preparingRecording)return;
        pendingShortcutNotice=null;pendingDisplacedShortcut=null;
        bool changed=false;
        clearingShortcutFocus=true;
        try
        {
            foreach(string key in keys)
            {
                var box=(HotkeyBox)inputs[key];
                if(box.IsCapturing)box.StopCapture();
                if(shortcutCaptureOwner==box){shortcutCaptureOwner=null;capturingKey=false;}
                if(GetShortcut(key).Length==0&&box.Value.Length==0)continue;
                SetShortcut(key,"");box.SetShortcut("");box.SetRegistrationFailure(false);
                startupHotkeyFailures.Remove(key);
                if(activeEncoderSettings is {IsDisposed:false} open)open.SynchronizeShortcutFromMain(key,"");
                changed=true;
            }
        }
        finally{clearingShortcutFocus=false;}
        if(changed)
        {
            MarkSettingsChanged();
            RefreshLocalShortcuts();
            RefreshDrawingClearShortcut();
            SetStatus(L.T("hotkeys.allCleared"),showDialog:false,passive:true);
        }
        if(IsHandleCreated&&!capturingKey)RegisterKeys();
    }
    void ApplyArrowTiming(){area.ArrowInitialDelayMs=settings.AreaArrowInitialDelayMs;area.ArrowRepeatDelayMs=settings.AreaArrowRepeatDelayMs;}
    void InitializeCaptureHotkeys()
    {
        foreach(var key in new[]{"RegionScreenshotKey","RegionCropScreenshotKey","CaptureLockXKey","CaptureLockYKey","CaptureCopyKey","DirectXScreenshotKey","FullScreenScreenshotKey","ActiveWindowScreenshotKey","ClientScreenshotKey"})
        {
            Hotkey(key,ShortcutLabel(key),GetShortcut(key));
            if(key is "CaptureLockXKey" or "CaptureLockYKey" or "CaptureCopyKey")
            {
                var title=inputs[key].Parent!.Controls.OfType<Label>().First();int indent=TextRenderer.MeasureText("가",title.Font,Size.Empty,TextFormatFlags.NoPadding).Width;
                var margin=title.Margin;title.Margin=new Padding(margin.Left+indent,margin.Top,margin.Right,margin.Bottom);
            }
            if(key=="FullScreenScreenshotKey")AddHelp(key,"fullscreen_screenshot",ShortcutLabel(key),L.T("screenshot.fullScreenSummary"));
            if(key=="DirectXScreenshotKey")AddHelp(key,"directx_screenshot",ShortcutLabel(key),L.T("screenshot.dxSummary"));
            if(key=="RegionScreenshotKey")AddHelp(key,"region_screenshot",ShortcutLabel(key),L.T("picker.summary"));
            if(key=="RegionCropScreenshotKey")
            {
                AddHelp(key,"screenshot_auto_crop",L.T("screenshot.autoCropTitle"),L.T("screenshot.autoCropSummary"));
                var shortcut=inputs[key];
                var row=shortcut.Parent!;
                var group=new Panel{Width=row.Width,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink};
                int rowIndex=panel.Controls.GetChildIndex(row);
                var rowMargin=row.Margin;
                group.Margin=rowMargin;
                group.Controls.Add(row);
                row.Location=Point.Empty;
                panel.Controls.Add(group);
                panel.Controls.SetChildIndex(group,rowIndex);

                var settingsButton=Button(group,L.T("settings.openScreenshot"),()=>OpenAdvancedSettings(1));
                settingsButton.Name="OpenScreenshotSettings";
                void PositionSettingsButton()
                {
                    settingsButton.Location=new Point(shortcut.Left,row.Bottom+rowMargin.Vertical+settingsButton.Margin.Top-10);
                }
                row.SizeChanged+=(_,_)=>PositionSettingsButton();
                row.Layout+=(_,_)=>PositionSettingsButton();
                PositionSettingsButton();
            }
        }
    }
    internal void CommitShortcut(string key,string value)
    {
        var old=SnapshotShortcuts(settings);pendingShortcutNotice=null;pendingDisplacedShortcut=null;
        try
        {
            (uint Mod,uint Key)? parsed=string.IsNullOrWhiteSpace(value)?null:Native.ParseKey(value);
            if(key is "CaptureLockXKey" or "CaptureLockYKey" or "CaptureCopyKey" && parsed is {Key:27 or 13 or 32 or 37 or 38 or 39 or 40})throw new ArgumentException(L.T("picker.duplicate"));
            var conflicts=ShortcutConflicts(old,key,value).ToArray();
            if(conflicts.Length>0)
            {
                ((HotkeyBox)inputs[key]).SetShortcut(old[key]);
                QueueShortcutConflict(conflicts);
                return;
            }
            SetShortcut(key,value);((HotkeyBox)inputs[key]).SetShortcut(value);MarkSettingsChanged();startupHotkeyFailures.Remove(key);RefreshLocalShortcuts();
            SetStatus(L.T("hotkeys.applied",ShortcutLabel(key)),showDialog:false,passive:true);
        }
        catch
        {
            pendingShortcutNotice=null;pendingDisplacedShortcut=null;
            foreach(var (field,text) in old){SetShortcut(field,text);((HotkeyBox)inputs[field]).SetShortcut(text);}RefreshLocalShortcuts();throw;
        }
        if(activeEncoderSettings is {IsDisposed:false} open)open.SynchronizeShortcutFromMain(key,value);
    }
    void ShowShortcutNotice()
    {
        var message=pendingShortcutNotice;var displaced=pendingDisplacedShortcut;pendingShortcutNotice=null;pendingDisplacedShortcut=null;if(message==null)return;
        void AfterClose()
        {
            if(displaced is not null&&IsHandleCreated&&!IsDisposed&&!Disposing&&!closingMain)
                BeginInvoke(()=>RevealDisplacedShortcut(displaced));
        }
        if(ShortcutNotice is {} notice){notice(message);AfterClose();}
        else ShowNotification(L.T("hotkeys.title"),message,AfterClose);
    }
}
