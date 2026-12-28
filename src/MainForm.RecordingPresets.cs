namespace FreedomSnapRec;
public sealed partial class MainForm
{
    TableLayoutPanel? recordingPresetRow;
    Button? saveRecordingPresetButton,editRecordingPresetsButton;
    void InitializeRecordingPresets()
    {
        recordingPresetRow=new TableLayoutPanel{Name="recordingPresetRow",Width=570,Height=34,ColumnCount=5,RowCount=1,Margin=new Padding(3,1,3,3)};
        foreach(var style in new[]{new ColumnStyle(SizeType.Percent,50),new ColumnStyle(SizeType.AutoSize),new ColumnStyle(SizeType.Absolute,36),new ColumnStyle(SizeType.AutoSize),new ColumnStyle(SizeType.Percent,50)})recordingPresetRow.ColumnStyles.Add(style);
        saveRecordingPresetButton=new Button{Name="saveRecordingPreset",Text=L.T("recPresets.saveButton"),Margin=Padding.Empty};
        editRecordingPresetsButton=new Button{Name="editRecordingPresets",Text=L.T("recPresets.editButton"),Margin=Padding.Empty};
        recordingPresetRow.Controls.Add(saveRecordingPresetButton,1,0);recordingPresetRow.Controls.Add(editRecordingPresetsButton,3,0);panel.Controls.Add(recordingPresetRow);
        void FitButtons()
        {
            int width=Math.Max(170,Math.Max(
                TextRenderer.MeasureText(saveRecordingPresetButton.Text,saveRecordingPresetButton.Font).Width,
                TextRenderer.MeasureText(editRecordingPresetsButton.Text,editRecordingPresetsButton.Font).Width)+24);
            saveRecordingPresetButton.Size=editRecordingPresetsButton.Size=new Size(width,32);
        }
        foreach(var button in new[]{saveRecordingPresetButton,editRecordingPresetsButton})
        {
            button.TextChanged+=(_,_)=>FitButtons();
            button.FontChanged+=(_,_)=>FitButtons();
        }
        FitButtons();
        saveRecordingPresetButton.Click+=(_,_)=>Try(()=>PresetDialog(SaveRecordingPreset));editRecordingPresetsButton.Click+=(_,_)=>Try(()=>PresetDialog(EditRecordingPresets));
    }
    internal RecordingPreset CaptureRecordingPreset(string name)
    {
        if(TargetBusy||preparingRecording)throw new InvalidOperationException(L.T("ui.098"));
        ReadSettingsCore(save:false);return RecordingPreset.Capture(name,settings);
    }
    void SaveRecordingPreset()
    {
        if(TargetBusy||preparingRecording)return;
        string path=RecordingPresetFile.PathFor(settings);var presets=RecordingPresetFile.Read(path,out var original);
        var captured=CaptureRecordingPreset("");string? name=AreaPresets.AskName(this,L.T("recPresets.saveTitle"),RecordingPreset.SuggestedName(settings),presets.Where(p=>p.DamagedSection is null).Select(p=>p.Name),allowOverwrite:true,overwriteMessageKey:"recPresets.overwrite");
        if(name is null)return;captured=captured with{Name=name};int index=presets.FindIndex(p=>p.DamagedSection is null&&p.Name==name);if(index<0)presets.Add(captured);else presets[index]=captured;
        RecordingPresetFile.Write(path,presets,original);SetStatus(L.T("recPresets.saved",name),showDialog:false);
    }
    void EditRecordingPresets()
    {
        if(TargetBusy||preparingRecording)return;
        string path=RecordingPresetFile.PathFor(settings);
        var initial=RecordingPresetFile.Read(path,out var original);
        using var dialog=new RecordingPresetEditorForm(initial,settings);
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        if(TargetBusy||preparingRecording)throw new InvalidOperationException(L.T("ui.098"));
        // Resolve a disconnected target before touching either settings or the preset file.
        if(dialog.SelectedToLoad is RecordingPreset selected)PrepareRecordingPreset(selected);
        var edited=dialog.Result;
        if(!initial.SequenceEqual(edited))RecordingPresetFile.Write(path,edited,original);
        if(dialog.SelectedToLoad is RecordingPreset load){ApplyRecordingPreset(load);SetStatus(L.T("recPresets.loaded",load.Name),showDialog:false);}
    }
    Settings PrepareRecordingPreset(RecordingPreset preset)
    {
        var draft=preset.Draft(settings);
        if(draft.RecordingTargetPolicy.Length>0)return draft;
        if(draft.CaptureTarget=="Display"&&!Screen.AllScreens.Any(s=>s.DeviceName==draft.CaptureDisplay))throw new InvalidOperationException(L.T("ui.079"));
        if(draft.CaptureTarget is "Window" or "GameWindow" && !(draft.CaptureTarget=="GameWindow"&&draft.GameWindowAutoDetect))draft.Area=WindowCapture.Prepare(draft);
        else if(draft.CaptureTarget=="Rectangle")draft.Area=settings.RectangleArea??area.CaptureArea;
        return draft;
    }
    internal void ApplyRecordingPreset(RecordingPreset preset)
    {
        if(TargetBusy||preparingRecording)throw new InvalidOperationException(L.T("ui.098"));
        var draft=PrepareRecordingPreset(preset);var previous=settings.Snapshot();
        try{ApplyRecordingPresetValues(draft);}
        catch{ApplyRecordingPresetValues(previous);throw;}
        if(activeEncoderSettings is {IsDisposed:false} dialog)
        {
            dialog.UpdateRecordingNameExtension(CurrentRecordingNameExtension());
            dialog.RefreshRecordingPresetOptions();
        }
        RefreshPendingSettings();PollEncoderPreflight(immediate:true);
    }
    void ApplyRecordingPresetValues(Settings draft)
    {
        changingLanguage=changingLiveAudio=changingWebcam=changingGain=changingKeyframeUnit=updatingAviFixedFps=true;panel.SuspendLayout();
        try
        {
            InvalidateTargetRequests();RecordingPreset.Copy(draft,settings);videoLosslessRequested=draft.VideoLossless;settings.CaptureWindowHandle=draft.CaptureWindowHandle;settings.CaptureWindowProcessId=draft.CaptureWindowProcessId;settings.Area=draft.Area;
            nonWindowCaptureApi=null;aviFixedFpsForced=false;
            void Combo(string key,string value){var box=(ComboBox)inputs[key];box.SelectedItem=box.Items.Cast<object>().FirstOrDefault(x=>x is LocalizedChoice c?c.Value==value:x.ToString()==value);if(box.SelectedIndex<0)throw new InvalidDataException(L.T("recPresets.invalid"));}
            Combo("Container",draft.Container);Combo("Codec",draft.Codec);direct.Checked=!settings.ShowWindowsAutomaticEncoding||draft.EncodingMode=="Direct";automatic.Checked=!direct.Checked;
            encoderChoiceSet=draft.Codec=="FFV1"?"FFV1":"Standard";standardEncoderChoice=draft.DirectEncoder=="Vulkan"?"CPU":draft.DirectEncoder;
            var encoders=(AppComboBox)inputs["DirectEncoder"];
            bool ffv1=draft.Codec=="FFV1";
            SetDirectEncoderChoices(encoders,DirectEncoderChoices(ffv1),ffv1?draft.Ffv1Encoder:draft.DirectEncoder);
            windowsH264.Checked=draft.H264SoftwareEncoder=="Windows";x264H264.Checked=!windowsH264.Checked;kvazaarH265.Checked=draft.H265SoftwareEncoder=="Kvazaar";x265H265.Checked=!kvazaarH265.Checked;
            svtAv1.Checked=draft.Av1SoftwareEncoder=="SVT-AV1";aomAv1.Checked=draft.Av1SoftwareEncoder=="libaom-av1";rav1eAv1.Checked=draft.Av1SoftwareEncoder=="rav1e";
            Combo("CaptureApi",draft.CaptureApi);Combo("QpMode",draft.QpMode);((QualityPicker)inputs["Quality"]).Value=draft.Quality;((NumericUpDown)inputs["Fps"]).Value=draft.Fps;
            Combo("KeyframeUnit",draft.KeyframeUnit);previousKeyframeUnit=((ComboBox)inputs["KeyframeUnit"]).SelectedIndex;SetKeyframeNumberFormat(draft.KeyframeUnit=="Seconds");((NumericUpDown)inputs["KeyframeInterval"]).Value=draft.KeyframeInterval;
            foreach(var (key,value) in new[]{("Mp4FastStart",draft.Mp4FastStart),("Hardware",draft.Hardware),("FixedFps",draft.Container=="avi"?draft.FixedFpsBeforeAvi:draft.FixedFps),("Cursor",draft.Cursor),("Webcam",draft.Webcam),("SystemAudio",draft.SystemAudio),("Microphone",draft.Microphone)})((CheckBox)inputs[key]).Checked=value;
            ((CheckBox)inputs["Drawing"]).Checked=draft.DrawingEnabled;
            ((CheckBox)inputs["TextOverlay"]).Checked=draft.TextOverlayEnabled;
            Combo("AudioCodec",draft.AudioCodec);Combo("SampleRate",draft.SampleRate.ToString());Combo("Channels",AudioChannelLayout.Choice(draft.Channels));
            loweredBitrate=null;var bitrate=(ComboBox)inputs["Bitrate"];bitrate.Items.Clear();bitrate.Items.AddRange(AudioEncodingOptions.BitrateChoices(draft.AudioCodec));Combo("Bitrate",draft.Bitrate.ToString());
            foreach(var (key,id) in new[]{("OutputDevice",draft.OutputDevice),("InputDevice",draft.InputDevice)})
            {
                var box=(ComboBox)inputs[key];var device=box.Items.Cast<Device>().FirstOrDefault(d=>d.Id==id);if(device is null){device=new Device(id,L.T("recPresets.unavailableDevice",id));box.Items.Add(device);}box.SelectedItem=device;
            }
            ((TrackBar)inputs["SystemAudioGain"]).Value=draft.SystemAudioGain;((TrackBar)inputs["MicrophoneGain"]).Value=draft.MicrophoneGain;
        }
        finally{changingLanguage=changingLiveAudio=changingWebcam=changingGain=changingKeyframeUnit=updatingAviFixedFps=false;panel.ResumeLayout(true);}
        RefreshAviFixedFps();ApplyDisplayChoice();
        RefreshFpsButton();RefreshDelayIcon(settings.RecordingDelaySeconds);
        RefreshTextPreview();UpdateDrawing();
    }
    void RefreshRecordingPresetButtons()
    {
        if(recordingPresetRow is not null)recordingPresetRow.Enabled=!TargetBusy&&!preparingRecording;
    }
}
