namespace FreedomSnapRec;
public sealed partial class MainForm
{
    internal static readonly string[] ExtraShortcutKeys={"RegionScreenshotKey","RegionCropScreenshotKey","DirectXScreenshotKey","FullScreenScreenshotKey","ActiveWindowScreenshotKey","ClientScreenshotKey","CaptureLockXKey","CaptureLockYKey","CaptureCopyKey"};
    static readonly string[] AllShortcutKeys=new[]{"StartKey","ScreenshotKey","PauseKey","HideKey","RegionScreenshotKey","RegionCropScreenshotKey","DirectXScreenshotKey","FullScreenScreenshotKey","ActiveWindowScreenshotKey","ClientScreenshotKey","CaptureLockXKey","CaptureLockYKey","CaptureCopyKey","WebcamPreviewKey","MousePreviewKey","MenuKey","MinimizeKey","CaptionPositionKey","CompactKey"}.Concat(TargetShortcutKeys).Concat(LocalTargetShortcutKeys).ToArray();
    internal Action<string>? ShortcutNotice;
    string? pendingShortcutNotice;
    string ShortcutBaseLabel(string key)=>L.T(key switch{"MenuKey"=>"menu.localKey","MinimizeKey"=>"window.minimizeKey","CaptionPositionKey"=>"area.positionKey","CompactKey"=>"compact.localKey","TextPreviewKey"=>"text.previewKey","DrawingToggleKey"=>"targetKeys.drawing","TextOverlayToggleKey"=>"targetKeys.text","WebcamPreviewKey"=>"webcam.previewKey","MousePreviewKey"=>"mouse.previewKey","SelectAreaKey"=>"hotkeys.selectArea","RectangleAreaKey"=>"targetKeys.rectangle","DisplayMenuKey"=>"targetKeys.display","WindowMenuKey"=>"targetKeys.window","AudioMp3Key"=>"targetKeys.mp3","AudioM4aKey"=>"targetKeys.m4a","AudioOpusKey"=>"targetKeys.opus","AudioWavKey"=>"targetKeys.wav","WindowClientMenuKey"=>"targetKeys.windowClient","GameWindowMenuKey"=>"targetKeys.gameWindow","PointerDisplayKey"=>"targetKeys.pointerDisplay","ActiveWindowTargetKey"=>"targetKeys.activeWindow","ActiveWindowClientTargetKey"=>"targetKeys.activeWindowClient","FpsDisplayKey"=>"targetKeys.fps","WebcamOnlyKey"=>"targetKeys.webcamOnly","SystemAudioToggleKey"=>"targetKeys.system","MicrophoneToggleKey"=>"targetKeys.microphone","WebcamToggleKey"=>"targetKeys.webcam","CursorToggleKey"=>"targetKeys.cursor","StartKey"=>"ui.055","ScreenshotKey"=>"screenshot.hotkey","PauseKey"=>"ui.056","HideKey"=>"ui.057","RegionScreenshotKey"=>"picker.regionKey","RegionCropScreenshotKey"=>"picker.regionCropKey","FullScreenScreenshotKey"=>"screenshot.fullScreenKey","DirectXScreenshotKey"=>"screenshot.dxKey","ActiveWindowScreenshotKey"=>"picker.activeWindowKey","ClientScreenshotKey"=>"picker.clientKey","CaptureLockXKey"=>"picker.lockXKey","CaptureLockYKey"=>"picker.lockYKey",_=>"picker.copyKey"});
    string ShortcutLabel(string key)
    {
        int local=Array.IndexOf(LocalTargetShortcutKeys,key);
        if(local>=0)return L.T("targetKeys.scopedLocal",ShortcutBaseLabel(TargetShortcutKeys[local]));
        return Array.IndexOf(TargetShortcutKeys,key)>=0?L.T("targetKeys.scopedGlobal",ShortcutBaseLabel(key)):ShortcutBaseLabel(key);
    }
    string GetShortcut(string key)=>(string)typeof(Settings).GetField(key)!.GetValue(settings)!;
    void SetShortcut(string key,string value)=>typeof(Settings).GetField(key)!.SetValue(settings,value);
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
        var old=AllShortcutKeys.ToDictionary(k=>k,GetShortcut);string oldPreview=settings.WebcamPreviewKey;pendingShortcutNotice=null;pendingDisplacedShortcut=null;
        try
        {
            (uint Mod,uint Key)? parsed=string.IsNullOrWhiteSpace(value)?null:Native.ParseKey(value);
            if(key is "CaptureLockXKey" or "CaptureLockYKey" or "CaptureCopyKey" && parsed is {Key:27 or 13 or 32 or 37 or 38 or 39 or 40})throw new ArgumentException(L.T("picker.duplicate"));
            if(key=="CompactKey"&&parsed is not null&&!string.IsNullOrWhiteSpace(settings.DrawingClearKey)&&Native.ParseKey(settings.DrawingClearKey)==parsed)throw new ArgumentException(L.T("draw.clearKeyConflict",settings.DrawingClearKey));
            var displaced=new List<string>();

            foreach(var other in AllShortcutKeys)
            {
                if(other==key||parsed==null||string.IsNullOrWhiteSpace(GetShortcut(other)))continue;
                if(Native.ParseKey(GetShortcut(other))!=parsed)continue;
                SetShortcut(other,"");((HotkeyBox)inputs[other]).SetShortcut("");displaced.Add(ShortcutLabel(other));pendingDisplacedShortcut??=other;
            }
            SetShortcut(key,value);((HotkeyBox)inputs[key]).SetShortcut(value);MarkSettingsChanged();startupHotkeyFailures.Remove(key);RefreshLocalShortcuts();
            string message=displaced.Count>0?L.T("hotkeys.replaced",value,string.Join(", ",displaced)):L.T("hotkeys.applied",ShortcutLabel(key));
            SetStatus(message,showDialog:false,passive:true);if(displaced.Count>0)pendingShortcutNotice=message;
        }
        catch
        {
            pendingShortcutNotice=null;pendingDisplacedShortcut=null;settings.WebcamPreviewKey=oldPreview;
            foreach(var (field,text) in old){SetShortcut(field,text);((HotkeyBox)inputs[field]).SetShortcut(text);}RefreshLocalShortcuts();throw;
        }
    }
    void ShowShortcutNotice()
    {
        var message=pendingShortcutNotice;var displaced=pendingDisplacedShortcut;pendingShortcutNotice=null;pendingDisplacedShortcut=null;if(message==null)return;
        if(ShortcutNotice is {} notice)notice(message);else ShowHotkeyNotice(L.T("hotkeys.title"),message);
        if(displaced is not null&&IsHandleCreated)BeginInvoke(()=>RevealDisplacedShortcut(displaced));
    }
}
