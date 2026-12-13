namespace FreedomSnapRec;
public sealed partial class MainForm
{
    Settings? savedSettings;
    string savedNextFileNumber="1";
    bool dirtyTrackingReady,memorySettingsChanged;
    void MarkSettingsChanged(){memorySettingsChanged=true;RefreshPendingSettings();}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool HasPendingSettings{get;private set;}
    static readonly string[] PendingKeys={"FpsDisplayMode","RecordingDelaySeconds","Mp4FastStart","Container","Codec","Fps","Quality","VideoLossless","KeyframeInterval","KeyframeUnit","QpMode","QpOverrides","DirectEncoder","DirectGpuDevice","H264SoftwareEncoder","H265SoftwareEncoder","HdrConversionGpu","H264Hdr","H265Hdr","Vp9Hdr","Av1Hdr","Av1SoftwareEncoder","Hardware","FixedFps","FixedFpsBeforeAvi","Cursor","Webcam","SystemAudio","Microphone","CaptureApi","OutputDevice","InputDevice","SystemAudioGain","MicrophoneGain","AudioCodec","Bitrate","SampleRate","Channels","OutputFolder","ScreenshotCursor","ScreenshotSoundEnabled","ScreenshotSoundFile"};
    // Controls can contain edits that have not yet been copied into Settings.
    // Mode is derived from capture target and audio inputs. EncodingMode uses the radio buttons.
    static readonly System.Reflection.FieldInfo[] PresetMemoryFields=RecordingPreset.Fields
        .Except(PendingKeys).Except([nameof(Settings.Mode),nameof(Settings.EncodingMode)])
        .Select(name=>typeof(Settings).GetField(name)!).ToArray();
    void InitializePendingSettings()
    {
        savedSettings=settings.Snapshot();savedNextFileNumber=settings.FileNumbers.NextText;dirtyTrackingReady=true;
        foreach(var control in inputs.Values.Distinct())
        {
            if(control is TrackBar slider)slider.ValueChanged+=(s,e)=>RefreshPendingSettings();
            else if(control is NumericUpDown number)number.ValueChanged+=(s,e)=>RefreshPendingSettings();
            else if(control is ComboBox combo){combo.TextChanged+=(s,e)=>RefreshPendingSettings();combo.SelectedIndexChanged+=(s,e)=>RefreshPendingSettings();}
            else if(control is TextBoxBase text)text.TextChanged+=(s,e)=>RefreshPendingSettings();
            else if(control is CheckBox check)check.CheckedChanged+=(s,e)=>RefreshPendingSettings();
            else if(control is RadioButton radio)radio.CheckedChanged+=(s,e)=>RefreshPendingSettings();
        }
        area.AreaChanged+=r=>RefreshPendingSettings();
        settings.Saved+=SettingsPersisted;
        Disposed+=(s,e)=>settings.Saved-=SettingsPersisted;
        RefreshPendingSettings();
    }
    void SettingsPersisted()
    {
        ToolPaths.Configure(settings);ApplyMainAdjustmentOptions();drawingController?.Toolbar.RefreshButtons();savedSettings=settings.Snapshot();savedNextFileNumber=settings.FileNumbers.NextText;memorySettingsChanged=false;RefreshPendingSettings();
    }
    object PendingValue(string key)=>key switch
    {
        "FpsDisplayMode"=>settings.FpsDisplayMode,
        "RecordingDelaySeconds"=>settings.RecordingDelaySeconds,
        "H264SoftwareEncoder"=>SelectedH264Software,
        "H265SoftwareEncoder"=>SelectedH265Software,
        "FixedFpsBeforeAvi"=>settings.FixedFpsBeforeAvi,
        "HdrConversionGpu"=>settings.HdrConversionGpu,
        "H264Hdr"=>settings.H264Hdr,
        "H265Hdr"=>settings.H265Hdr,
        "Vp9Hdr"=>settings.Vp9Hdr,
        "Av1Hdr"=>settings.Av1Hdr,
        "Av1SoftwareEncoder"=>SelectedAv1Software,
        "DirectGpuDevice"=>settings.DirectGpuDevice,
        "DirectEncoder"=>((EncoderChoice)((ComboBox)inputs[key]).SelectedItem!).Id,
        "OutputDevice" or "InputDevice"=>((Device)((ComboBox)inputs[key]).SelectedItem!).Id,
        "SystemAudioGain" or "MicrophoneGain"=>((TrackBar)inputs[key]).Value,
        "VideoLossless"=>videoLosslessRequested,
        "QpOverrides"=>settings.QpOverrides,
        "Fps"=>N(key),
        "Quality" when settings.CaptureTarget!="Webcam"&&LosslessOptions.IsLossless(S("Codec"))=>settings.Quality,
        "Quality"=>N(key),
        "AudioCodec" when settings.CaptureTarget=="Audio"=>settings.AudioCodec,
        "KeyframeInterval"=>((NumericUpDown)inputs[key]).Value,
        "Mp4FastStart" or "Hardware" or "FixedFps" or "Cursor" or "Webcam" or "SystemAudio" or "Microphone" or "ScreenshotCursor" or "ScreenshotSoundEnabled"=>B(key),
        "CaptureApi"=>nonWindowCaptureApi??S(key),
        "Bitrate" or "SampleRate"=>int.Parse(S(key)),
        "Channels"=>AudioChannelLayout.Count(S(key)),
        "ScreenshotSoundFile"=>ScreenshotSoundPaths.Store(inputs[key].Text,AppContext.BaseDirectory),
        _=>S(key)
    };
    static bool SamePendingValue(string key,object? left,object? right)
    {
        if(key=="OutputFolder")return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath((string)left!)),Path.TrimEndingDirectorySeparator(Path.GetFullPath((string)right!)),StringComparison.OrdinalIgnoreCase);
        if(key=="ScreenshotSoundFile")return string.Equals(ScreenshotSoundPaths.Resolve((string)left!,AppContext.BaseDirectory),ScreenshotSoundPaths.Resolve((string)right!,AppContext.BaseDirectory),StringComparison.OrdinalIgnoreCase);
        return Equals(left,right);
    }
    void RefreshPendingSettings()
    {
        if(!dirtyTrackingReady||savedSettings is null||changingLanguage||IsDisposed)return;
        bool pending=false;
        try
        {
            foreach(string key in PendingKeys)
            {
                if(!SamePendingValue(key,PendingValue(key),typeof(Settings).GetField(key)!.GetValue(savedSettings))){pending=true;break;}
            }
            pending|=(direct.Checked?"Direct":"Automatic")!=savedSettings.EncodingMode;
            if(!pending)pending=PresetMemoryFields.Any(field=>!Equals(field.GetValue(settings),field.GetValue(savedSettings)));
            pending|=settings.TextOverlay!=savedSettings.TextOverlay||settings.TextOverlayShowPreview!=savedSettings.TextOverlayShowPreview;
            pending|=settings.MouseShowEffects!=savedSettings.MouseShowEffects||settings.WebcamShowPreview!=savedSettings.WebcamShowPreview;
            if(settings.CaptureTarget=="Rectangle")pending|=area.CaptureArea!=savedSettings.Area;
        }
        catch(Exception e) when(e is ArgumentException or InvalidOperationException or FormatException or OverflowException or NullReferenceException or IOException or NotSupportedException)
        {pending=true;}
        pending|=memorySettingsChanged||settings.FileNumbers.NextText!=savedNextFileNumber;
        HasPendingSettings=pending;
        saveButton.Enabled=pending&&session?.Active!=true&&session?.Finalizing!=true;
        saveButton.UseVisualStyleBackColor=false;
        saveButton.BackColor=pending?bottom.BackColor:SystemColors.Control;
        recordHint.SetToolTip(saveButton,L.T(pending?"save.pendingHint":"save.cleanHint"));
    }
}
