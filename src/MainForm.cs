using System.Diagnostics;
using ScreenRecorderLib;

namespace FreedomSnapRec;
public sealed partial class MainForm : Form
{
    readonly Settings settings;
    readonly AreaForm area;
    IRecordingSession? session;
    readonly RadioButton automatic=new(){Text=L.T("ui.000"),AutoSize=true};
    readonly RadioButton direct=new(){Text=L.T("ui.001"),AutoSize=true};
    readonly Label encoderSummary=new(){AutoSize=true,MaximumSize=new Size(570,0)};
    readonly MainSettingsPanel panel=new(){Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(16,6,16,16)};
    readonly Dictionary<string,Control> inputs=new();
    readonly Label status=new(){AutoSize=false,AutoEllipsis=true,UseMnemonic=false,Width=650,Height=28,Text=L.T("ui.002")};
    string statusDetails=L.T("ui.002");
    readonly Button record=new(){Text=L.T("button.record"),Width=100,Height=48,BackColor=Color.Firebrick,ForeColor=Color.White,FlatStyle=FlatStyle.Flat,Font=new Font("맑은 고딕",14,FontStyle.Bold)};
    readonly ToolTip recordHint=new(){AutoPopDelay=12000,ShowAlways=true};
    readonly PauseButton pause=new();
    readonly Panel pauseHost=new(){Size=new Size(48,48),Margin=new Padding(3)};
    readonly FormWheelFilter wheelFilter;
    readonly HelpService help=new();
    readonly Button compactButton=new(){Text=L.T("button.collapse"),Width=72,Height=48,AccessibleName=L.T("ui.005")};
    readonly FlowLayoutPanel bottom;
    readonly FlowLayoutPanel controls;
    readonly Button saveButton,folderButton,browseOutputButton,infoButton;
    readonly Panel timeSlot=new(){Width=105,Height=48,Margin=new Padding(3)};
    readonly Label recordingTime=new(){Text="00:00:00",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Font=new Font("Consolas",14,FontStyle.Bold),Visible=false,AccessibleName=L.T("ui.006")};
    
    Size expandedSize;
    bool compact;
    bool capturingKey;
    readonly List<int> hotkeys=new();
    readonly System.Windows.Forms.Timer timer=new(){Interval=1000};
    readonly ComboBox presets=new AppComboBox(){Width=110,DropDownStyle=ComboBoxStyle.DropDownList};
    readonly bool preview;
    readonly ComboBox languageSelector=new AppComboBox(){Width=100,DropDownStyle=ComboBoxStyle.DropDownList};
    readonly Button advancedSettings=new SettingsButton();
    readonly Panel settingsRow=new(){Width=570,Height=54,Margin=new Padding(3,0,3,3)};
    readonly Dictionary<Control,(string? Text,string? Accessible)> localizedControls=new();
    bool changingLanguage;
    bool editingEncoderSettings;
    Rectangle? recordingMonitor;
    public MainForm(Settings settings,bool preview=false)
    {
        using(var iconStream=typeof(MainForm).Assembly.GetManifestResourceStream("FreedomSnapRec.ApplicationIcon"))
        {
            if(iconStream is not null)
            {
                var applicationIcon=new Icon(iconStream);
                Icon=applicationIcon;
                Disposed+=(_,_)=>applicationIcon.Dispose();
            }
        }
        StartupBenchmarks.Probe?.Invoke("main-constructor-body-start");SuspendLayout();panel.SuspendLayout();this.settings=settings;ToolPaths.Configure(settings);this.preview=preview;expandedSize=new Size(settings.WindowWidth,settings.WindowHeight);Size=expandedSize;MinimumSize=new Size(635,420);
        L.Load(settings.Language);StartupBenchmarks.Probe?.Invoke("main-language-reloaded");
        StartPosition=settings.WindowLocation.HasValue?FormStartPosition.Manual:FormStartPosition.CenterScreen;if(settings.WindowLocation is Point initialPosition)Location=WindowPlacement.Restore(initialPosition,Size,Screen.AllScreens.Select(x=>x.WorkingArea));Font=new Font("맑은 고딕",10);Controls.Add(panel);
        var languageRow=settingsRow;
        advancedSettings.Click+=(s,e)=>Try(OpenAdvancedSettings);
        saveButton=new Button{Text=L.T("ui.060").ReplaceLineEndings(" "),Height=32};saveButton.Click+=(s,e)=>Try(SaveSettings);languageRow.Controls.Add(saveButton);
        languageSelector.Items.AddRange(new object[]{"한국어","English"});languageSelector.SelectedIndex=settings.Language=="en-US"?1:0;
        help.Add(languageRow,"settings_saving",L.T("settings.savingTitle"),L.T("settings.savingSummary"));
        languageRow.Controls.OfType<Button>().Last().Location=new Point(136,2);
        InitializeStartMinimized(languageRow);
        languageSelector.Location=new Point(495,0);languageSelector.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        languageRow.Controls.Add(languageSelector);languageRow.Controls.Add(new Label{Text=L.T("language.label"),AutoSize=false,TextAlign=ContentAlignment.MiddleRight,Location=new Point(355,0),Size=new Size(132,languageSelector.Height),Anchor=AnchorStyles.Top|AnchorStyles.Right});panel.Controls.Add(languageRow);
        languageSelector.SelectedIndexChanged+=(s,e)=>ChangeLanguage();
        wheelFilter=new FormWheelFilter(this,()=>panel,()=>settings.MainScrollPixels,()=>qualitySlider.Focused?qualitySlider:qpSlider,scrollOverride:_=>MainWindowMoveOnly);Application.AddMessageFilter(wheelFilter);
        area=new AreaForm(StartupCaptureArea.Restore(settings,Screen.AllScreens.Select(s=>s.Bounds).ToArray())){BorderColors=settings.CaptureBorderColors};ApplyArrowTiming();
        area.AreaChanged+=r=>
        {
            var previous=settings.Area;
            try
            {
                if(session?.Active==true)session.MoveArea(r);
                if(!TargetBusy&&settings.CaptureTarget=="Rectangle"&&r!=previous)InvalidateTargetRequests();
                settings.Area=r;if(settings.CaptureTarget=="Rectangle")settings.RectangleArea=r;
                if(previous.Size!=r.Size)activeEncoderSettings?.RefreshWebcamRecordingTarget();
            }
            catch(Exception e){area.SetArea(previous);SetStatus(e.Message,L.T("ui.007"),true);}
        };
        area.NoRecordingRequested+=()=>
        {
            if(CanCloseArea)Try(SelectNoRecording);
        };
        area.PauseRequested+=()=>Try(()=>{if(session?.Active==true&&!session.Finalizing){session.TogglePause();UpdateRecordingVisual();}});area.RecordRequested+=()=>ToggleRecording();area.ScreenshotRequested+=RequestScreenshot;area.DrawingToggleRequested+=()=>{if(inputs.TryGetValue("Drawing",out var drawing)&&drawing.Enabled)((SourceToggle)drawing).Checked=!((SourceToggle)drawing).Checked;};
        var sourceRow=Row("");
        InitializeTargetMenu(sourceRow);
        foreach(var (key,title,value) in new[]{("Cursor","ui.038",settings.Cursor),("SystemAudio","ui.039",settings.SystemAudio),("Microphone","ui.040",settings.Microphone)})
        {var toggle=new SourceToggle(key,title,value);inputs[key]=toggle;sourceRow.Controls.Add(toggle);toggle.CheckedChanged+=(s,e)=>SourceToggleChanged(key);}
        TextBox("OutputFolder",L.T("ui.053"),settings.OutputFolder);
        inputs["OutputFolder"].Width=270;
        inputs["OutputFolder"].Parent!.Controls.OfType<Label>().Single().Width=100;
        browseOutputButton=Button((FlowLayoutPanel)inputs["OutputFolder"].Parent!,L.T("ui.054"),ChangeOutputFolder);
        folderButton=Button((FlowLayoutPanel)inputs["OutputFolder"].Parent!,L.T("ui.061"),()=>{var folder=Path.GetFullPath(inputs["OutputFolder"].Text);Directory.CreateDirectory(folder);Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});});
        InitializePresetRow();
        InitializeContainer();
        Combo("Codec",L.T("ui.021"),new[]{"H264","HEVC","VP9","AV1","FFV1","UtVideo","MPEG4"},settings.Codec);
        AddHelp("Codec","video_codec",L.T("ui.021"),L.T("lossless.summary"));
        AddHelp("Container","video_format",L.T("ui.020"),L.T("format.summary"));
        var encodingMode=Row(L.T("ui.022"));encodingMode.Controls.Add(direct);encodingMode.Controls.Add(automatic);
        encodingMode.Margin=new Padding(encodingMode.Margin.Left,encodingMode.Margin.Top,encodingMode.Margin.Right,0);
        help.Add(encodingMode,"encoding_mode",L.T("ui.022"),L.T("ui.067"));
        inputs["AutomaticMode"]=automatic;inputs["DirectMode"]=direct;
        automatic.Checked=settings.ShowWindowsAutomaticEncoding&&settings.EncodingMode!="Direct";direct.Checked=!automatic.Checked;
        var encoders=new AppComboBox{Width=365,DropDownStyle=ComboBoxStyle.DropDownList};
        encoders.Items.AddRange(DirectEncoderChoices(ffv1:false));
        encoders.SelectedItem=FindDirectEncoder(encoders.Items.Cast<EncoderChoice>().ToArray(),settings.DirectEncoder);encoders.DropDown+=(_,_)=>encoders.DropDownWidth=Math.Max(encoders.Width,encoders.Items.Cast<EncoderChoice>().Max(e=>TextRenderer.MeasureText(e.ToString(),encoders.Font).Width)+32);inputs["DirectEncoder"]=encoders;Row(L.T("ui.024")).Controls.Add(encoders);
        AddHelp("DirectEncoder","direct_encoding",L.T("ui.025"),L.T("ui.026"));
        InitializeH264SoftwareChoice();InitializeH265SoftwareChoice();InitializeAv1SoftwareChoice();InitializeSoftwareChoiceSlot();
        // Encoder details remain in help; no persistent explanatory row.
        Combo("CaptureApi",L.T("ui.027"),new[]{"DesktopDuplication","WindowsGraphicsCapture"},settings.CaptureApi);
        Number("Fps",L.T("label.fps"),settings.Fps,1,240);InitializeQuality();
        ((NumericUpDown)inputs["Fps"]).ValueChanged+=(_,_)=>activeEncoderSettings?.RefreshWebcamRecordingTarget();
        Number("KeyframeInterval",L.T("ui.029"),settings.KeyframeInterval,0,100000);
        var keyframeUnit=new AppComboBox{Width=135,DropDownStyle=ComboBoxStyle.DropDownList};
        keyframeUnit.Items.AddRange(new object[]{new LocalizedChoice("Seconds"),new LocalizedChoice("Frames")});keyframeUnit.SelectedIndex=settings.KeyframeUnit=="Frames"?1:0;
        inputs["KeyframeUnit"]=keyframeUnit;inputs["KeyframeInterval"].Parent!.Controls.Add(keyframeUnit);InitializeKeyframeUnitButtons(keyframeUnit);
        Check("Mp4FastStart",L.T("mp4.faststart"),settings.Mp4FastStart);
        inputs["Mp4FastStart"].Margin=new Padding(17,3,3,3);
        AddHelp("Mp4FastStart","mp4_faststart",L.T("mp4.faststart"),L.T("mp4.faststartSummary"));
        AlignMoovHelp();
        InitializeRecordingPresets();
        AddHelp("KeyframeInterval","keyframe",L.T("ui.031"),L.T("ui.032"));ArrangeKeyframeRow();
        ((NumericUpDown)inputs["KeyframeInterval"]).ValueChanged+=(s,e)=>UpdateEncoderChoice();
        Check("Hardware",L.T("ui.033"),settings.Hardware);
        AddHelp("Hardware","hardware_encoding",L.T("ui.034"),L.T("ui.035"));
        MoveHardwareOption();
        automatic.CheckedChanged+=(s,e)=>UpdateEncoderChoice();direct.CheckedChanged+=(s,e)=>UpdateEncoderChoice();
        var videoCodecs=(AppComboBox)inputs["Codec"];
        videoCodecs.UseDisabledItemBackground=item=>item is string codec&&!SupportsContainer(codec,S("Container"));
        videoCodecs.SelectedIndexChanged+=(s,e)=>OnVideoCodecChanged();encoders.SelectedIndexChanged+=(s,e)=>
        {
            if(!changingEncoderChoices&&!changingLanguage&&encoderChoiceSet=="Standard"&&S("Codec")!="FFV1"&&encoders.SelectedItem is EncoderChoice choice)
                settings.DirectGpuDevice=choice.DeviceKey??"";
            UpdateEncoderChoice();
        };
        ((ComboBox)inputs["Container"]).SelectedIndexChanged+=(s,e)=>{NormalizeContainer();ApplyContainerAudioDefault();UpdateEncoderChoice();};
        UpdateEncoderChoice();
        AddHelp("CaptureApi","capture_method",L.T("ui.027"),L.T("ui.036"));
        Check("FixedFps",L.T("fps.fixed"),settings.Container=="avi"?settings.FixedFpsBeforeAvi:settings.FixedFps);
        RefreshAviFixedFps();
        StartupBenchmarks.Probe?.Invoke("before-audio-devices");DeviceCombo("OutputDevice",L.T("ui.041"),false,settings.OutputDevice);DeviceCombo("InputDevice",L.T("ui.042"),true,settings.InputDevice);StartupBenchmarks.Probe?.Invoke("after-audio-devices");
        Combo("AudioCodec",L.T("ui.043"),AudioEncodingOptions.Codecs,settings.AudioCodec);
        Combo("Bitrate",L.T("ui.044"),AudioEncodingOptions.BitrateChoices(settings.AudioCodec),settings.Bitrate.ToString());
        Combo("SampleRate",L.T("ui.045"),new[]{"22050","24000","32000","44100","48000"},settings.SampleRate.ToString());
        Combo("Channels",L.T("ui.046"),AudioChannelLayout.Choices,AudioChannelLayout.Choice(settings.Channels));
        InitializeAudioChoices();
        AddHelp("Fps","video_settings",L.T("ui.049"),L.T("ui.050"));
        ArrangeFpsOptions();
        AddHelp("AudioCodec","audio_settings",L.T("ui.051"),L.T("ui.052"));
        InitializeGlobalShortcutOptions();
        ((CheckBox)inputs["AllowOverlappingHotkeys"]).CheckedChanged+=(_,_)=>{settings.AllowOverlappingHotkeys=B("AllowOverlappingHotkeys");MarkSettingsChanged();RegisterKeys();};
        InitializeShortcutCaution();
        Hotkey("StartKey",L.T("ui.055"),settings.StartKey);Hotkey("PauseKey",L.T("ui.056"),settings.PauseKey);Hotkey("HideKey",L.T("ui.057"),settings.HideKey);
        Hotkey("WebcamPreviewKey","┌ "+L.T("webcam.previewKey"),settings.WebcamPreviewKey);
        AddHelp("WebcamPreviewKey","overlay_display",L.T("webcam.previewKey"),L.T("overlay.displayHelp"));
        Hotkey("MousePreviewKey","└ "+L.T("mouse.previewKey"),settings.MousePreviewKey);
        InitializeTargetShortcuts();
        InitializeScreenshotSoundControls();Hotkey("ScreenshotKey",L.T("screenshot.hotkey"),settings.ScreenshotKey);
        InitializeCaptureHotkeys();
        Hotkey("DrawingClearKey",L.T("draw.clearKeyMain"),settings.DrawingClearKey);
        InitializeMenuShortcut();InitializeCompactShortcut();
        AddHelp("StartKey","hotkeys",L.T("ui.058"),L.T("ui.059"));
        controls=Row("");AppButtonDrawing.PreserveOriginal(controls);controls.Width=600;controls.MinimumSize=new Size(600,0);controls.MaximumSize=new Size(600,0);controls.Padding=Padding.Empty;
        advancedSettings.Text="";advancedSettings.AutoSize=false;advancedSettings.Size=new Size(36,48);advancedSettings.ImageAlign=ContentAlignment.MiddleCenter;advancedSettings.TextImageRelation=TextImageRelation.Overlay;
        timeSlot.Controls.Add(advancedSettings);timeSlot.Controls.Add(recordingTime);
        pause.Dock=DockStyle.Fill;pauseHost.Controls.Add(pause);pause.AttachHintHost(pauseHost);
        controls.WrapContents=false;controls.Margin=Padding.Empty;controls.Controls.Add(timeSlot);controls.Controls.Add(targetButton);controls.Controls.Add(record);controls.Controls.Add(pauseHost);controls.Controls.Add(screenshot);
        screenshot.Click+=(s,e)=>RequestScreenshot();screenshot.MouseEnter+=(s,e)=>RefreshScreenshotButton();
        compactButton.Click+=(s,e)=>Try(ToggleCompact);
        InitializeWebcamButton();InitializeTextButton();InitializeDrawingButton();InitializeFpsButton();InitializeRecordingDelay();
        foreach(var key in new[]{"SystemAudio","Microphone","Webcam","Cursor"}){var toggle=inputs[key];toggle.Size=new Size(44,44);toggle.Margin=new Padding(1,3,1,3);controls.Controls.Add(toggle);}
        controls.Controls.Add(inputs["TextOverlay"]);controls.Controls.Add(inputs["Drawing"]);controls.Controls.Add(fpsButton);controls.Controls.Add(delayButton);
        // Disabled toggles pass mouse input to the toolbar. Keep their settings
        // menus accessible without enabling the recording switches.
        var menuToggles=new[]{inputs["Webcam"],inputs["Cursor"],inputs["TextOverlay"],inputs["Drawing"]};
        controls.MouseUp+=(_,e)=>
        {
            if(e.Button!=MouseButtons.Right)return;
            foreach(var toggle in menuToggles)
            {
                if(toggle.Enabled||!toggle.Visible||!toggle.Bounds.Contains(e.Location))continue;
                toggle.ContextMenuStrip?.Show(controls,e.Location);
                return;
            }
        };
        panel.Controls.Remove(sourceRow);sourceRow.Dispose();
        infoButton=Button(controls,L.T("ui.062"),()=>help.ShowProgramInfo(this));
        infoButton.AutoSize=false;infoButton.Size=new Size(84,48);infoButton.Font=new Font(Font.FontFamily,9);settingsRow.Controls.Add(infoButton);
        ConfigureToolbar();
        ImmediateTooltips.Attach(recordHint,record);
        record.Click+=(s,e)=>ToggleRecording();pause.Click+=(s,e)=>Try(()=>{session?.TogglePause();UpdateRecordingVisual();});panel.Controls.Add(status);
        panel.Controls.Remove(controls);panel.Controls.Remove(status);
        bottom=new FlowLayoutPanel(){Dock=DockStyle.Top,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true,Padding=Padding.Empty,BackColor=Color.FromArgb(225,235,245)};
        var statusRow=new Panel{Width=600,Height=28,Margin=Padding.Empty};
        AppButtonDrawing.PreserveOriginal(statusRow);
        status.Dock=DockStyle.Fill;compactButton.Dock=DockStyle.Right;
        statusRow.Controls.Add(status);statusRow.Controls.Add(compactButton);
        bottom.Controls.Add(controls);bottom.Controls.Add(statusRow);Controls.Add(bottom);
        bottom.SizeChanged+=(s,e)=>statusRow.Width=Math.Max(100,bottom.ClientSize.Width-bottom.Padding.Horizontal);
        status.Click+=(s,e)=>OpenStatusDetails();
        // A real trailing control keeps the final hotkey row above the viewport edge at the scroll limit.
        panel.Controls.Add(new Panel{Name="scrollEndSpacer",Width=1,Height=Math.Max(0,Font.Height+16-15),Margin=Padding.Empty,TabStop=false});
        Shown+=(s,e)=>{if(settings.WindowLocation is Point location)Location=WindowPlacement.Restore(location,Size,Screen.AllScreens.Select(x=>x.WorkingArea));Try(RestoreStartupTarget);ClearStartupFocus();if(preview)return;D3D12HookConnection.Warmup();Try(ApplyMainCaptureExclusion);UpdateAreaVisibility();RegisterKeys();BeginInvoke(new Action(CheckStartupRecovery));if(!settings.StartMinimized)BeginInvoke(new Action(()=>{if(!IsDisposed&&WindowState!=FormWindowState.Minimized&&!Application.OpenForms.Cast<Form>().Any(f=>f!=this&&f.Modal))Activate();}));};
        Resize+=(_,_)=>{
            if(!toolbarSizeDeferred||WindowState!=FormWindowState.Normal)return;
            toolbarSizeDeferred=false;
            BeginInvoke(new Action(()=>{if(IsDisposed||Disposing)return;ArrangeToolbar();if(compact)ResizeCompact();}));
        };
        status.TextChanged+=(s,e)=>{if(compact)ResizeCompact();};
        FormClosing+=HandleClosing;
        timer.Tick+=(s,e)=>{if(session?.Active==true){SetStatus(L.T(session.Paused?"recording.pausedStatus":"recording.status",session.Frames)+(session is DirectRecordingSession directSession?" · "+directSession.EncoderName:""),showDialog:false);UpdateRecordingVisual();}};timer.Start();
        storageTimer.Tick+=(s,e)=>CheckStorageSpace();if(!preview)storageTimer.Start();
        if(settings.CompactWindow)SetCompact(true,false);
        UpdateRecordingVisual();
        InitializeAudioGainControls();InitializeDeviceButtons();InitializeSectionLines();InitializeBoldCodecChoices();
        InitializeMessageHistory();RememberLocalizedControls(this);InitializeBackgroundFocusReset(this);
        ApplyLanguageText();
        targetTimer.Start();
        InitializeEncoderPreflight();
        InitializeWebcamDetection();InitializeWebcamLivePreview();InitializeMouseEffects();
        InitializeGpuDetection();
        InitializePendingSettings();InitializeKeyframePolicy();InitializeFunctionKeys();
        if(!preview)ApplyStartupMinimized();
        Disposed+=(s,e)=>{dxScreenshotLifetime.Cancel();screenshotCapture.Dispose();};
        targetTimer.Tick+=(s,e)=>ObserveScreenshotConfiguration();
        panel.ResumeLayout(true);ResumeLayout(true);ApplyWindowTheme();
    }
    void ClearStartupFocus()
    {
        ActiveControl=null;
        var quality=(ComboBox)inputs["Quality"];
        quality.SelectionStart=quality.Text.Length;quality.SelectionLength=0;
    }
    void RememberLocalizedControls(Control parent)
    {
        foreach(Control c in parent.Controls){if(c is not TextBoxBase and not ComboBox and not NumericUpDown)localizedControls[c]=(L.KeyFor(c.Text),c.AccessibleName is null?null:L.KeyFor(c.AccessibleName));RememberLocalizedControls(c);}
    }
    void ApplyLanguageText()
    {
        changingLanguage=true;
        Text=L.T("main.windowTitle",Path.GetFileName(settings.ConfigPath),"1.1.0");
        SuspendLayout();panel.SuspendLayout();
        foreach(var (control,keys) in localizedControls){if(keys.Text is not null)control.Text=L.T(keys.Text);if(keys.Accessible is not null)control.AccessibleName=L.T(keys.Accessible);}
        foreach(var combo in inputs.Values.OfType<ComboBox>().Where(c=>c is not QualityPicker))
        {
            var selected=combo.SelectedIndex;var items=combo.Items.Cast<object>().ToArray();
            combo.BeginUpdate();combo.Items.Clear();combo.Items.AddRange(items);combo.SelectedIndex=selected;combo.EndUpdate();
        }
        foreach(var box in inputs.Values.OfType<HotkeyBox>()){box.RefreshLanguage();if(box.Parent is null)continue;var title=box.Parent.Controls.OfType<Label>().First();title.Height=Math.Max(32,TextRenderer.MeasureText(title.Text,title.Font,new Size(title.Width,0),TextFormatFlags.WordBreak).Height+2);}
        foreach(var toggle in inputs.Values.OfType<SourceToggle>())toggle.RefreshLanguage();
        RefreshWebcamButton();
        foreach(var row in panel.Controls.OfType<FlowLayoutPanel>())foreach(var label in row.Controls.OfType<Label>().Where(c=>!c.AutoSize&&c.Width is 140 or 170))label.Height=Math.Max(32,TextRenderer.MeasureText(label.Text,label.Font,new Size(label.Width,0),TextFormatFlags.WordBreak).Height+2);
        changingLanguage=false;
        RefreshToolbarText();ArrangeAreaToggleButton();RefreshAudioModeNoticeLayout();
        RefreshFpsChoiceText();
        UpdateTargetControls();
        SetStatus(L.T("ui.002"),showDialog:false);UpdateEncoderChoice();UpdateRecordingVisual();area.RefreshVisual();
        panel.ResumeLayout(true);ResumeLayout(true);if(compact)ResizeCompact();
    }
    void ChangeLanguage()
    {
        if(changingLanguage)return;
        if(session?.Active==true||session?.Finalizing==true){changingLanguage=true;languageSelector.SelectedIndex=settings.Language=="en-US"?1:0;changingLanguage=false;return;}
        settings.Language=languageSelector.SelectedIndex==1?"en-US":"ko-KR";
        var error=L.Load(settings.Language);MarkSettingsChanged();ApplyLanguageText();
        if(error is not null&&!preview)HelpService.ShowText(this,L.T("ui.105"),L.T("language.invalid",error));
    }
    FlowLayoutPanel Row(string label){var r=new FlowLayoutPanel(){AutoSize=true,Width=570,MinimumSize=new Size(570,0),MaximumSize=new Size(570,0),WrapContents=true};if(label!="")r.Controls.Add(new Label(){Text=label,Width=140,AutoSize=false,Height=32,TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(0,0,0,0)});panel.Controls.Add(r);return r;}
    Button Button(Control r,string text,Action action){var b=new Button(){Text=text,AutoSize=true};b.Click+=(s,e)=>Try(action);r.Controls.Add(b);return b;}
    void AddHelp(string key,string topic,string title,string fallback)
    {
        var row=inputs[key].Parent!;help.Add(row,topic,title,fallback);
        if(key is "Codec" or "DirectEncoder" or "CaptureApi" or "AudioCodec")
        {
            var button=row.Controls.OfType<Button>().Last(b=>b.Tag?.ToString()==topic);var margin=button.Margin;button.Margin=new Padding(margin.Left,margin.Top-1,margin.Right,margin.Bottom+1);
        }
    }
    sealed record EncoderChoice(string Id,string Name,string? DeviceKey=null,bool Available=true,bool DetectionPending=false){public override string ToString()=>DeviceKey is not null?Name:Id switch{"CPU"=>L.T("ui.023"),"AMD"=>L.T("encoder.amd"),"NVIDIA"=>L.T("encoder.nvidia"),"Intel"=>L.T("encoder.intel"),"Vulkan" when DeviceKey is null=>L.T("encoder.vulkan"),_=>Name};}
    void UpdateEncoderChoice()
    {
        if(changingLanguage||changingEncoderChoices)return;
        if(!inputs.ContainsKey("Hardware"))return;
        RefreshDirectEncoderChoices();
        bool idle=session?.Active!=true&&session?.Finalizing!=true;
        bool video=settings.CaptureTarget is not ("NoRecording" or "Audio" or "Webcam");
        if(idle&&video)NormalizeContainer();
        bool lossless=video&&LosslessOptions.IsLossless(S("Codec")),vp9=video&&S("Codec")=="VP9";
        if(idle&&lossless)
        {
            if(!direct.Checked)direct.Checked=true;
            if(S("Codec")!="FFV1"&&((ComboBox)inputs["DirectEncoder"]).SelectedIndex!=0)((ComboBox)inputs["DirectEncoder"]).SelectedIndex=0;
        }
        if(idle&&vp9){if(!direct.Checked)direct.Checked=true;var cpu=(ComboBox)inputs["DirectEncoder"];if(cpu.SelectedIndex!=0)cpu.SelectedIndex=0;}
        automatic.Enabled=idle&&video&&!lossless&&!vp9;direct.Enabled=idle&&video;
        inputs["DirectEncoder"].Enabled=idle&&video&&direct.Checked&&S("Codec") is not ("UtVideo" or "MPEG4" or "VP9");inputs["Hardware"].Enabled=idle&&video&&automatic.Checked&&!lossless&&!vp9;
        bool ffv1Gpu=S("Codec")=="FFV1"&&((EncoderChoice)((ComboBox)inputs["DirectEncoder"]).SelectedItem!).Id=="Vulkan";
        if(inputs.ContainsKey("KeyframeInterval"))
        {
            bool allIntra=videoLosslessRequested&&S("Codec")=="AV1"&&Av1SoftwareOptions.UsesSvtAllIntra(SelectedEncoderSettings());
            inputs["KeyframeInterval"].Enabled=inputs["KeyframeUnit"].Enabled=idle&&video&&S("Codec")!="UtVideo"&&!ffv1Gpu&&!allIntra;
        }
        var encoderBox=(ComboBox)inputs["DirectEncoder"];
        var encoder=(EncoderChoice)encoderBox.SelectedItem!;
        if(idle&&S("Codec")=="MPEG4"&&encoder.Id!="CPU")
        {
            encoderBox.SelectedIndex=0;
            SetStatus(L.T("encoder.mpeg4Cpu"),showDialog:false);
            encoder=(EncoderChoice)encoderBox.SelectedItem!;
        }
        RefreshH264SoftwareChoice(idle,video,encoder.Id);RefreshH265SoftwareChoice(idle,video,encoder.Id);RefreshAv1SoftwareChoice(idle,video,encoder.Id);RefreshCodecItemLabels();
        if(inputs.ContainsKey("QpMode"))RefreshQpModeDisplay(idle);
        NormalizeCpuHevcKeyframes();
        NormalizeAudioChoices();RefreshContainerButtons();RefreshQualityControls();RefreshAdvancedEncodingButton();RefreshAviFixedFps();RefreshMoovAvailability();
        if(ffv1DiscoveryDeferred&&video)StartFfv1GpuDiscovery();
        QueueAdvancedOptionWarmup();
        if(activeEncoderSettings is {IsDisposed:false} dialog)dialog.UpdateRecordingNameExtension(CurrentRecordingNameExtension());
        var ffv1Hdr=video&&S("Codec")=="FFV1"?SelectedEncoderSettings():null;
        var h264Hdr=video&&settings.H264Hdr&&S("Codec")=="H264"?SelectedEncoderSettings():null;
        if(h264Hdr is not null&&inputs.ContainsKey("QpMode"))h264Hdr.QpMode=S("QpMode");
        encoderSummary.Text=NoRecording?L.T(settings.Language=="ko-KR"?"target.noRecordingNotice":"target.noRecording"):h264Hdr is not null&&HdrH264Options.Enabled(h264Hdr)?L.T("hdr.experimental")+" · "+HdrH264Options.ProfileName(h264Hdr)+" / "+HdrH264Options.ChromaName(h264Hdr)+" / 10-bit":ffv1Hdr is not null&&HdrFfv1Options.Enabled(ffv1Hdr)?L.T("hdr.label")+" · FFV1 / "+HdrFfv1Options.FormatLabel(ffv1Hdr):video&&settings.Av1Hdr&&S("Codec")=="AV1"&&direct.Checked&&encoder.Id is "CPU" or "AMD" or "NVIDIA"?L.T("hdr.experimental")+" · AV1 Main / 4:2:0 / 10-bit":video&&settings.Vp9Hdr&&S("Codec")=="VP9"?L.T("hdr.experimental")+" · VP9 Profile 2 / 4:2:0 / 10-bit":video&&HevcHdrActive(encoder.Id)?HevcHdrSummary(encoder.Id):settings.CaptureTarget=="Webcam"?L.T("webcam.onlyEncoding",S("Container")=="webm"?"VP9":"H.264",S("Container")=="webm"?"WebM":S("Container").ToUpperInvariant()):!video?L.T("ui.066"):lossless?L.T(ffv1Gpu?"ffv1.gpuSummary":"lossless.summary"):automatic.Checked?L.T("ui.067"):S("Codec")=="MPEG4"&&encoder.Id!="CPU"?L.T("ui.068"):L.T("encoder.summary",S("Codec"),encoder.ToString());
    }
    void ToggleCompact()=>SetCompact(!compact,true);
    void SetCompact(bool value,bool persist)
    {
        if(value==compact)return;
        if(value){expandedSize=WindowState==FormWindowState.Normal?Size:RestoreBounds.Size;WindowState=FormWindowState.Normal;}
        compact=value;PlaceLogButton();panel.Visible=!compact;infoButton.Visible=!compact;
        compactButton.Text=compact?L.T("button.expand"):L.T("button.collapse");settings.CompactWindow=compact;
        MinimumSize=compact?new Size(200,0):new Size(ExpandedMinimumWidth,420);MaximumSize=Size.Empty;
        UpdateRecordingVisual();
        if(compact)ResizeCompact();else Size=expandedSize;
        settings.WindowWidth=expandedSize.Width;settings.WindowHeight=expandedSize.Height;
        if(persist)MarkSettingsChanged();
    }
    void ResizeCompact()
    {
        if(WindowState!=FormWindowState.Normal){toolbarSizeDeferred=true;return;}
        int width=controls.Width+controls.Margin.Horizontal+bottom.Padding.Horizontal;
        bottom.PerformLayout();ClientSize=new Size(width,bottom.GetPreferredSize(new Size(width,0)).Height);
    }
    void SaveWindowState(){var size=compact?expandedSize:WindowState==FormWindowState.Normal?Size:RestoreBounds.Size;settings.WindowWidth=size.Width;settings.WindowHeight=size.Height;settings.CompactWindow=compact;settings.WindowLocation=WindowState==FormWindowState.Normal?Location:RestoreBounds.Location;}
    sealed record LocalizedChoice(string Value){public override string ToString()=>L.ChoiceText(Value);}
    void Combo(string key,string label,string[] options,string value){var c=new AppComboBox(){Width=320,DropDownStyle=ComboBoxStyle.DropDownList};if(key is "Codec" or "CaptureApi"){c.FormattingEnabled=true;c.Format+=(s,e)=>{if(e.ListItem is string codec)e.Value=key=="Codec"&&codec=="AV1"?L.Av1Text(Av1AmdSelected):L.ChoiceText(codec);};}if(key is "Mode" or "Channels" or "KeyframeUnit" or "QpMode"){c.Items.AddRange(options.Select(v=>new LocalizedChoice(v)).ToArray());c.SelectedItem=c.Items.Cast<LocalizedChoice>().FirstOrDefault(v=>v.Value==value);}else{c.Items.AddRange(options);c.SelectedItem=value;}if(c.SelectedIndex<0)c.SelectedIndex=0;inputs[key]=c;Row(label).Controls.Add(c);}
    void Number(string key,string label,decimal value,int min,int max){var n=new NumericUpDown(){Width=130,Minimum=min,Maximum=max,Value=value};if(key=="Fps")n.Increment=settings.FpsSmallStep;if(key is "Fps" or "KeyframeInterval")n.Font=new Font(Font.FontFamily,12f,Font.Style,GraphicsUnit.Point);inputs[key]=n;Row(label).Controls.Add(n);}
    internal void ApplyMainCaptureExclusion()
    {
        if(IsHandleCreated&&!Native.SetWindowDisplayAffinity(Handle,settings.ExcludeMainWindowFromCapture?0x11u:0u))
            throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
    }
    void OpenAdvancedSettings()=>OpenAdvancedSettings(false);
    string CurrentRecordingNameExtension()=>EffectiveMode=="소리만"?AudioEncodingOptions.AudioOnlyExtension(S("AudioCodec")):"."+S("Container");
    void OpenAdvancedSettings(bool webcamTab)=>OpenAdvancedSettings(webcamTab?2:0);
    internal bool ResetRequested;
    EncoderSettingsForm? activeEncoderSettings;bool closingMain;
    void OpenAdvancedSettings(int tabIndex)
    {
        drawingController?.Toolbar.SuppressHintsUntilPointerMoves();
        if(activeEncoderSettings is {IsDisposed:false} open){open.PlaceOnOwnerMonitor(this,true);if(open.Tabs.Enabled)open.Tabs.SelectedIndex=tabIndex;open.Activate();return;}
        if(RecordingSettingsLocked)throw new InvalidOperationException(L.T("ui.078"));
        var previousEditor=activeEncoderSettings;
        bool wasEditing=editingEncoderSettings;
        EncoderSettingsForm? created=null;
        try{ShowAdvancedSettings(tabIndex,ref created);}
        catch
        {
            activeEncoderSettings=previousEditor;
            editingEncoderSettings=wasEditing;
            if(created is not null)
            {
                if(shortcutCaptureOwner is {} box&&created.Contains(box)&&UpdateShortcutCapture(box,false))RegisterKeys();
                created.Dispose();
            }
            throw;
        }
        UpdateDrawing();
    }
    void ShowAdvancedSettings(int tabIndex,ref EncoderSettingsForm? created)
    {
        editingEncoderSettings=true;
        webcamLive.Suspend(wait:false);
        string previousScreenshotMode=settings.ScreenshotProcessingMode;
        var originalTheme=(appliedWindowTheme??ThemeFiles.Read(settings.ThemeFile)) with{AreaColors=area.BorderColors};bool originalButtonMode=appliedWindowTheme is null?settings.CustomButtonDrawing:appliedWindowButtonMode;bool originalTitleBar=appliedWindowTheme is null?settings.ThemeTitleBar:appliedWindowTitleBar;
        var dialog=created=new EncoderSettingsForm(settings,CurrentRecordingNameExtension(),deferInitialization:true);dialog.TargetShortcutsRequested+=key=>Try(()=>OpenTargetShortcutsAt(key));dialog.ThemePreviewRequested+=(theme,mode,titleBar)=>{if(!closingMain&&!IsDisposed)PreviewWindowTheme(theme,mode,titleBar);};dialog.PlaceOnOwnerMonitor(this);activeEncoderSettings=dialog;dialog.ShowRecoveryRequested=ShowRecoveryDialog;dialog.Tabs.SelectedIndex=tabIndex;
        dialog.WebcamReleaseStarted=RememberSettingsWebcamRelease;
        dialog.PendingWebcamRelease=PendingSettingsWebcamRelease;
        dialog.WebcamTargetFps=()=>N("Fps");
        dialog.WebcamTargetSize=()=>TryOverlayPreviewBounds(out var bounds)?WebcamPreviewCaptureBounds(bounds).Size:settings.Area.Size;
        foreach(string option in new[]{"Webcam","Cursor","TextOverlay","Drawing"})dialog.BindRecordingOption(option,(SourceToggle)inputs[option]);
        dialog.BindFpsRecordingOption(()=>settings.FpsDisplayMode,mode=>Try(()=>SetFpsDisplayMode(mode)));
        IEnumerable<Control> Descendants(Control parent){foreach(Control child in parent.Controls){yield return child;foreach(var nested in Descendants(child))yield return nested;}}
        var hookedSettingsKeys=new HashSet<HotkeyBox>();
        dialog.HandlesPassingPreviewShortcut=HandlesPassingPreviewShortcut;
        void HookSettingsKeys()
        {
            foreach(var box in Descendants(dialog).OfType<HotkeyBox>())
                if(hookedSettingsKeys.Add(box))
                    box.CaptureChanged+=active=>
                    {
                        if(ReferenceEquals(activeEncoderSettings,dialog)&&UpdateShortcutCapture(box,active)&&!active&&!IsDisposed)RegisterKeys();
                    };
        }
        HookSettingsKeys();dialog.SettingsControlsAdded+=HookSettingsKeys;
        dialog.SettingsInitializationFailed+=error=>dialog.BeginInvoke(new Action(()=>
        {
            if(!dialog.IsDisposed)dialog.Close();
            if(!closingMain&&!IsDisposed)SetStatus(error.Message,forceDialog:true);
        }));
        dialog.FfmpegUpdated+=()=>StartFfv1GpuDiscovery(force:true);
        dialog.UseRecordingCountdown.CheckedChanged+=(_,_)=>PreviewRecordingCountdown(dialog.UseRecordingCountdown.Checked);
        dialog.FormClosed+=async(_,_)=>
        {
            try
            {
                if(shortcutCaptureOwner is {} box&&hookedSettingsKeys.Contains(box))UpdateShortcutCapture(box,false);
                if(!closingMain&&!IsDisposed){PreviewRecordingCountdown(null);if(savedSettings is not null&&settings.SettingsWindowHeight!=savedSettings.SettingsWindowHeight)MarkSettingsChanged();}
                if(dialog.DialogResult!=DialogResult.OK&&!closingMain&&!IsDisposed)PreviewWindowTheme(originalTheme,originalButtonMode,originalTitleBar);
                if(closingMain||IsDisposed)return;
                if(dialog.DialogResult==DialogResult.OK)
                {
                    // Save reads the main controls, even while the old camera is closing.
                    UpdateSettingsShortcuts(dialog.RejectedShortcutConflicts,dialog.RejectedDraftShortcutConflicts);
                    MarkSettingsChanged();
                    RegisterKeys();
                    ToolPaths.Configure(settings);StartFfv1GpuDiscovery();RefreshWebcamButton();
                    if(!settings.ShowWindowsAutomaticEncoding)direct.Checked=true;
                    UpdateEncoderChoice();UpdateRecordingVisual();ApplyMainCaptureExclusion();ApplyArrowTiming();
                    ApplyMainAdjustmentOptions();ApplyWindowTheme();RefreshDrawingClearShortcut();drawingController?.Toolbar.RefreshButtons();
                    if(previousScreenshotMode!=settings.ScreenshotProcessingMode){screenshotCapture.Invalidate();screenshotConfiguration=null;}
                }
                await dialog.WebcamInputReleased.WaitAsync(TimeSpan.FromSeconds(5));if(closingMain||IsDisposed)return;
                if(dialog.ResetRequested){if(TargetBusy)throw new InvalidOperationException(L.T("ui.078"));if(capturingScreenshot||screenshotSaves.PendingCount>0)throw new InvalidOperationException(L.T("screenshot.wait"));settings.ResetToDefaults();ResetRequested=true;BeginInvoke(new Action(Close));}
            }
            catch(Exception error){if(!IsDisposed)SetStatus(error.Message,forceDialog:true);}
            finally
            {
                if(ReferenceEquals(activeEncoderSettings,dialog))
                {
                    activeEncoderSettings=null;editingEncoderSettings=shortcutDialog is not null;
                    if(!closingMain&&!ResetRequested&&!IsDisposed)
                    {
                        if(!capturingKey&&dialog.DialogResult!=DialogResult.OK)RegisterKeys();
                        UpdateDrawing();
                    }
                }
            }
        };
        dialog.Show(this);
    }
    bool GlobalShortcutsBlocked=>recoveryDialogOpen||capturingKey||activePicker is not null||selectingRecordingArea||(editingEncoderSettings&&activeEncoderSettings is null&&shortcutDialog is null);
    bool CanInvokeGlobalShortcut(int id)=>(!NoRecording||id is not (1 or 2 or 4))&&(!GlobalShortcutsBlocked||
        (id is >=4 and <=7 or RegionCropShortcutId or DirectXScreenshotShortcutId or FullScreenScreenshotShortcutId)&&(presetDialogDepth>0||recoveryDialogOpen)&&!capturingKey&&activePicker is null&&!selectingRecordingArea);
    bool CanRecordWithMenuOpen=>!recoveryDialogOpen&&!capturingKey&&activePicker is null&&!selectingRecordingArea;
    bool RecordingSettingsLocked=>preparingRecording||TargetBusy;
    readonly Dictionary<ToolStripMenuItem,Control?> idleMenuItems=new();
    void BindIdleMenuItem(ToolStripMenuItem item,Action activate,Control? source=null)
    {
        bool Available()=>!RecordingSettingsLocked&&source?.Enabled!=false;
        void Sync(object? sender,EventArgs e)=>item.Enabled=Available();
        idleMenuItems.Add(item,source);
        item.Enabled=Available();
        if(source!=null)source.EnabledChanged+=Sync;
        item.Click+=(_,_)=>{if(Available())Try(activate);};
        item.Disposed+=(_,_)=>
        {
            idleMenuItems.Remove(item);
            if(source!=null)source.EnabledChanged-=Sync;
        };
    }
    void AddToolbarSettings(ContextMenuStrip menu,string label,int tab)
    {
        var item=new ToolStripMenuItem(L.T(label));
        menu.Items.Add(item);
        BindIdleMenuItem(item,()=>OpenAdvancedSettings(tab));
        menu.Opening+=(_,_)=>
        {
            item.Text=L.T(label);
            item.Enabled=!RecordingSettingsLocked;
        };
    }
    void LockOpenSettings(bool busy)
    {
        busy|=RecordingSettingsLocked;
        advancedSettings.Enabled=!busy;
        foreach(var (item,source) in idleMenuItems)
            item.Enabled=!busy&&source?.Enabled!=false;
        activeEncoderSettings?.SetRecordingBusy(busy);
        mainClearAllShortcuts.Enabled=!busy;
        if(shortcutDialog is TargetShortcutDialog {IsDisposed:false} targetShortcuts)targetShortcuts.ClearAllShortcuts.Enabled=!busy;
        if(shortcutDialog is {IsDisposed:false})foreach(var box in inputs.Values.OfType<HotkeyBox>().Where(b=>b.FindForm()==shortcutDialog)){if(box.Parent is not null)box.Parent.Enabled=!busy;}
    }
    void Check(string key,string label,bool value){var c=new CheckBox(){Text=label,Checked=value,AutoSize=true};inputs[key]=c;Row("").Controls.Add(c);}
    void TextBox(string key,string label,string value){var t=new TextBox(){Text=value,Width=365};inputs[key]=t;Row(label).Controls.Add(t);}
    void ChangeOutputFolder()
    {
        if(TargetBusy)throw new Exception(L.T("ui.080"));
        using var picker=new FolderBrowserDialog{Description=L.T("ui.081"),UseDescriptionForTitle=true,ShowNewFolderButton=true};
        var current=inputs["OutputFolder"].Text;if(Directory.Exists(current))picker.SelectedPath=Path.GetFullPath(current);
        if(picker.ShowDialog(this)!=DialogResult.OK)return;
        if(TargetBusy)throw new Exception(L.T("ui.080"));
        var selected=Path.GetFullPath(picker.SelectedPath);
        settings.OutputFolder=selected;MarkSettingsChanged();inputs["OutputFolder"].Text=selected;
        SetStatus(L.T("ui.082"));
    }
    void Hotkey(string key,string label,string value)
    {
        bool local=key is "CompactKey" or "MenuKey" or "MinimizeKey" or "CaptionPositionKey";
        var t=new HotkeyBox(value){Width=local?120:160};inputs[key]=t;var row=Row(label);row.Controls.Add(t);
        var title=row.Controls.OfType<Label>().First();title.Width=280;title.Height=Math.Max(32,TextRenderer.MeasureText(title.Text,title.Font,new Size(280,0),TextFormatFlags.WordBreak).Height+2);
        if(local)
        {
            var escape=Button(row,"ESC",t.AssignEscape);
            escape.AutoSizeMode=AutoSizeMode.GrowAndShrink;
        }
        var clear=Button(row,L.T("ui.083"),t.ClearShortcut);
        if(local)clear.AutoSizeMode=AutoSizeMode.GrowAndShrink;
        var margin=clear.Margin;clear.Margin=new Padding(margin.Left,margin.Top-1,margin.Right,margin.Bottom+1);
        t.FitAssignedValue(local?120:160,()=>row.ClientSize.Width-row.Padding.Horizontal-title.Width-title.Margin.Horizontal-t.Margin.Horizontal);
        WireHotkey(key,t);
    }
    void UpdateRecordingVisual()
    {
        bool active=session?.Active==true, saving=RecordingSaving;LockOpenSettings(preparingRecording||active||saving);
        RefreshRecordingOutputControls();
        languageSelector.Enabled=!active&&!saving;
        targetButton.Enabled=!active&&!saving;targetButton.Visible=!active&&!saving;
        if(inputs.ContainsKey("Cursor"))inputs["Cursor"].Enabled=!active&&!saving&&settings.CaptureTarget is not ("NoRecording" or "Audio" or "GameWindow");
        RefreshWebcamButton();
        record.Text=saving?L.T("ui.084"):active?L.T("ui.085"):L.T("button.record");
        RefreshCompactShortcutHint();
        recordHint.SetToolTip(record,L.T(active?"record.stopHint":"record.startHint")+"\n"+ShortcutHints.Global(settings.StartKey));
        ThemeControlStyling.SetRecordingButtonState(record,active,NoRecording);record.Enabled=!saving&&!NoRecording;
        pause.Enabled=active&&!saving;pause.SetState(active&&session?.Paused==true,settings.PauseKey);
        saveButton.Visible=!active&&!saving;saveButton.Enabled=!active&&!saving;
        RefreshPendingSettings();
        advancedSettings.Visible=!active&&!saving;
        recordingTime.Visible=active||saving;
        recordingTime.Text=FormatElapsed(session?.Elapsed??TimeSpan.Zero);
        if(recordingTime.Visible)recordingTime.BringToFront();
        RefreshQualityControls();
        ArrangeToolbar();
        RefreshLiveAudioControls();RefreshPresetAvailability();RefreshRecordingPresetButtons();UpdateAreaInteraction();area.Paused=session?.Paused==true;area.RecordingTime=active||saving?recordingTime.Text:"";RefreshAreaCaptionActions();area.RefreshVisual();if(compact)ResizeCompact();
    }
    internal static string FormatElapsed(TimeSpan elapsed)=>$"{(long)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    record Device(string Id,string Name){public override string ToString()=>Id.Length==0?L.T("ui.087"):Name;}
    void DeviceCombo(string key,string label,bool input,string selected)
    {
        var c=new AppComboBox(){Width=365,DropDownStyle=ComboBoxStyle.DropDownList};c.Items.Add(new Device("",L.T("ui.087")));
        try { if(input)foreach(var d in Recorder.GetSystemAudioCaptureDevices())c.Items.Add(new Device(d.DeviceName,d.FriendlyName));
              else foreach(var d in Recorder.GetSystemAudioLoopbackDevices())c.Items.Add(new Device(d.DeviceName,d.FriendlyName)); }
        catch(Exception e){SetStatus(L.T("ui.088")+e.Message);}
        c.SelectedIndex=0;foreach(Device d in c.Items)if(d.Id==selected)c.SelectedItem=d;inputs[key]=c;Row(label).Controls.Add(c);
    }
    void SelectArea()
    {
        if(TargetBusy||selectingRecordingArea)return;selectingRecordingArea=true;
        try{area.Hide();using var picker=new SelectionForm();picker.ShowDialog();if(picker.SelectedArea is Rectangle r){UseCustomArea();settings.Area=r;settings.RectangleArea=r;area.SetArea(r);}}
        finally{selectingRecordingArea=false;UpdateAreaVisibility();}
    }
    void UpdateAreaVisibility()
    {
        areaToggleButton.Checked=settings.AreaHidden;
        areaToggleButton.Enabled=settings.CaptureTarget=="Rectangle";
        // Full-display recording never needs an oversized border window. Keep capture bounds separate.
        if(preview||NoRecording||startupAreaDeferred||settings.CaptureTarget is "Display" or "Window" or "GameWindow" or "Audio" or "Webcam"||settings.AreaHidden||!IsHandleCreated||targetMenu.Visible)area.Hide();
        else if(!area.Visible){if(!area.Locked&&!area.FixedArea)area.RecoverCaption();area.Show();}
        activeEncoderSettings?.RefreshWebcamRecordingTarget();
    }
    void ToggleArea()
    {
        if(settings.CaptureTarget!="Rectangle")return;
        settings.AreaHidden=!settings.AreaHidden;
        UpdateAreaVisibility();
        MarkSettingsChanged();
    }
    int N(string k)=>k=="Quality"
        ?TryMainQuality(out int quality)?quality:throw new InvalidOperationException(L.T("quality.invalid"))
        :(int)((NumericUpDown)inputs[k]).Value;
    string S(string k)=>k=="Mode"?EffectiveMode:inputs[k] is HotkeyBox hotkey?hotkey.Value:inputs[k] is ComboBox combo?combo.SelectedItem is LocalizedChoice choice?choice.Value:combo.SelectedItem?.ToString()??combo.Text:inputs[k].Text;
    bool B(string k)=>((CheckBox)inputs[k]).Checked;
    void ReadSettings()=>ReadSettingsCore(save:false);
    void ReadSettingsCore(bool save)
    {
        if(area.Locked)throw new Exception(L.T("ui.089"));
        if(settings.CaptureTarget=="Rectangle"){settings.Area=area.CaptureArea;settings.RectangleArea=settings.Area;}
        else if(settings.CaptureTarget!="Audio")ApplyDisplayChoice();
        settings.Mode=EffectiveMode;settings.Container=S("Container");settings.Codec=S("Codec");settings.Fps=N("Fps");if(settings.CaptureTarget=="Webcam"||!LosslessOptions.IsLossless(settings.Codec)&&(!VideoLosslessActive||TryMainQuality(out _)))settings.Quality=N("Quality");
        settings.Mp4FastStart=B("Mp4FastStart");settings.VideoLossless=videoLosslessRequested;
        settings.KeyframeInterval=((NumericUpDown)inputs["KeyframeInterval"]).Value;
        settings.KeyframeUnit=S("KeyframeUnit");
        settings.QpMode=S("QpMode");
        settings.H264SoftwareEncoder=SelectedH264Software;settings.H265SoftwareEncoder=SelectedH265Software;settings.Av1SoftwareEncoder=SelectedAv1Software;
        settings.EncodingMode=direct.Checked?"Direct":"Automatic";ReadDirectEncoder(settings);
        if(settings.CaptureTarget!="Webcam"){LosslessOptions.Validate(settings);Vp9Options.Validate(settings);}
        if(settings.CaptureTarget!="Webcam"&&settings.EncodingMode=="Direct"&&settings.Mode!="소리만")_ = DirectEncoderOptions.Name(settings);
        settings.Webcam=B("Webcam");settings.Hardware=B("Hardware");settings.FixedFps=B("FixedFps");settings.Cursor=B("Cursor");settings.SystemAudio=B("SystemAudio");settings.Microphone=B("Microphone");
        settings.SystemAudioGain=((TrackBar)inputs["SystemAudioGain"]).Value;settings.MicrophoneGain=((TrackBar)inputs["MicrophoneGain"]).Value;
        settings.CaptureApi=nonWindowCaptureApi??S("CaptureApi");
        settings.OutputDevice=((Device)((ComboBox)inputs["OutputDevice"]).SelectedItem!).Id;settings.InputDevice=((Device)((ComboBox)inputs["InputDevice"]).SelectedItem!).Id;
        if(settings.CaptureTarget!="Audio")settings.AudioCodec=S("AudioCodec");settings.Bitrate=int.Parse(S("Bitrate"));settings.SampleRate=int.Parse(S("SampleRate"));settings.Channels=AudioChannelLayout.Count(S("Channels"));
        settings.ScreenshotCursor=B("ScreenshotCursor");settings.ScreenshotSoundEnabled=B("ScreenshotSoundEnabled");settings.ScreenshotSoundFile=ScreenshotSoundPaths.Store(inputs["ScreenshotSoundFile"].Text,AppContext.BaseDirectory);
        settings.OutputFolder=Path.GetFullPath(S("OutputFolder"));settings.StartKey=S("StartKey");settings.PauseKey=S("PauseKey");settings.HideKey=S("HideKey");settings.ScreenshotKey=S("ScreenshotKey");settings.WebcamPreviewKey=S("WebcamPreviewKey");settings.MousePreviewKey=S("MousePreviewKey");
        foreach(var key in ExtraShortcutKeys)SetShortcut(key,S(key));foreach(var key in TargetShortcutKeys.Concat(LocalTargetShortcutKeys))SetShortcut(key,S(key));
        ValidateRecordingShortcutAssignments();
        if(settings.CaptureTarget!="Webcam"&&settings.Container=="avi"&&settings.Codec is "AV1" or "HEVC" or "VP9")throw new Exception(L.T("ui.096"));
        if(settings.AudioCodec=="MP3" && settings.SampleRate<32000 && settings.Bitrate>160 && settings.Mode!="화면만")throw new Exception(L.T("ui.097"));
        if(settings.Mode!="화면만")AudioEncodingOptions.Validate(settings);SaveWindowState();if(save)settings.Save();
    }
    void SaveSettings(){if(session?.Active==true||session?.Finalizing==true)throw new Exception(L.T("ui.098"));ReadSettingsCore(save:true);RegisterKeys();SetStatus(L.T("ui.099"));}

    internal Func<Settings,IRecordingSession>? RecordingSessionFactory;
    bool preparingRecording;
    bool recordingCompletionPending;
    bool RecordingSaving=>session?.Finalizing==true||recordingCompletionPending&&session?.Active!=true;
    void ToggleRecording()=>ToggleRecordingCore(skipDelay:false);
    void ToggleRecordingCore(bool skipDelay)=>RecordingCommand(skipDelay,startOnly:false);
    async void RecordingCommand(bool skipDelay,bool startOnly,AutoGameRequest? game=null)
    {
        try{await RunRecordingCommand(skipDelay,startOnly,game);}
        catch(ToolPaths.MissingToolsException error)
        {
            if(closingMain||Disposing||IsDisposed)return;
            string title=L.T("ui.105");
            SetStatus(error.Message,title,showDialog:false);
            if(!preview)ShowNotification(title,error.Message,()=>
            {
                if(closingMain||Disposing||IsDisposed||TargetBusy||preparingRecording)return;
                Try(()=>OpenAdvancedSettings(EncoderSettingsForm.ToolsTabIndex));
            });
        }
        catch(Exception error){if(!closingMain&&!Disposing&&!IsDisposed)SetStatus(error.Message,L.T("ui.105"),true);}
    }
    async Task RunRecordingCommand(bool skipDelay,bool startOnly,AutoGameRequest? game=null)
    {
        if(!CanRecordWithMenuOpen||preparingRecording||activeEncoderSettings?.ToolsUpdating==true)return;
        if(RecordingSaving)return;
        if(session?.Active==true)
        {
            if(!startOnly){session.Stop();ClearRecordingWarning();UpdateRecordingVisual();SetStatus(L.T("ui.101"));}
            return;
        }
        if(NoRecording)return;
        if(recordingDelayTimer.Enabled){if(!startOnly)CancelRecordingDelay();return;}
        int targetRevision=game?.Revision??recordingTargetRevision;
        bool SelectionChanged()
        {
            if(targetRevision==recordingTargetRevision)return false;
            SetStatus(L.T("delay.cancelled"),showDialog:false);
            return true;
        }
        ShowRecordingAttempt();
        if(SelectionChanged())return;
        if(IsAutoGameMode)game??=RequestedGame();
        if(capturingScreenshot){DeferRecordingStart(skipDelay,game,targetRevision);return;}
        recordingStartAfterScreenshot=null;
        if(game is {} request&&!AutoGameReadyForRecording(skipDelay,request))return;
        ResolveDynamicRecordingTarget();if(RestoreMissingTargetWindow())return;
        if(direct.Checked&&EffectiveMode!="소리만"&&settings.CaptureTarget!="Webcam"&&FailedFfv1Device&&!gpuChangePending&&gpuRefresh is not {IsCompleted:false}&&Ffv1VulkanDevices.IsCurrent(settings,ffv1GpuDiscovery))
        {
            SetStatus(L.T("ffv1.vulkanProbeFailed",CurrentDirectEncoder),showDialog:false);
            return;
        }
        if(direct.Checked&&EffectiveMode!="소리만"&&WaitingForDirectGpu)
        {
            if(GpuInventory.Detection.IsCompletedSuccessfully)UpdateEncoderChoice();
            if(WaitingForDirectGpu){SetStatus(L.T("encoder.deviceDetecting"),showDialog:false);return;}
        }
        if(!skipDelay&&RecordingCountdownEnabled&&settings.RecordingDelaySeconds>0){BeginRecordingDelay();return;}
        ClearRecordingWarning();
        // Webcam-only preparation can invoke FFmpeg before a session is constructed.
        if(RecordingSessionFactory is null)ToolPaths.EnsureAvailable(settings);
        preparingRecording=true;RefreshAreaCaptionActions();
        AdvancedRecordingDraft? openDraft=null;
        Settings? previousAdvanced=null;
        EncoderSettingsForm.FileNameDraft? previousFileNames=null;
        (bool Input,bool Output)? audioDeviceControls=null;
        bool started=false;
        try
        {
            LockOpenSettings(true);
            if(RecordingSessionFactory is null && EffectiveMode!="화면만" && (B("SystemAudio")||B("Microphone")))
            {
                var audioSupport=await X265Availability.ForRecording(settings);
                if(closingMain||Disposing||IsDisposed||SelectionChanged())return;
                if(EffectiveMode!="화면만" && (B("SystemAudio")||B("Microphone")))
                    X265Availability.RequireAudio(settings.CaptureTarget=="Audio"?settings.AudioCodec:S("AudioCodec"),audioSupport);
            }
            // Resolve the selected device before opening the webcam or allocating output paths.
            async Task VerifyRecordingGpu()
            {
                if(RecordingSessionFactory is not null||!direct.Checked||EffectiveMode=="소리만"||settings.CaptureTarget=="Webcam")return;
                var choice=CurrentDirectEncoder;
                if(S("Codec")=="FFV1"&&choice.Id=="Vulkan"&&settings.Ffv1VulkanDevice.Length>0)
                    await PrepareVulkanDeviceForRecording();
                else if(choice.Id is "AMD" or "NVIDIA" or "Intel"&&choice.DeviceKey is not null&&
                    !await RefreshGpuInventoryAsync())throw new IOException(L.T("encoder.deviceDetecting"));
            }
            await VerifyRecordingGpu();
            if(closingMain||Disposing||IsDisposed||SelectionChanged())return;
            if(RecordingSessionFactory is null && softwareHevcSelectable)
            {
                var support=await X265Availability.ForRecording(settings);
                if(closingMain||Disposing||IsDisposed||SelectionChanged())return;
                if(softwareHevcSelectable)X265Availability.Require(support,SelectedH265Software);
            }
            if(settings.CaptureTarget=="Webcam")((CheckBox)inputs["Webcam"]).Checked=true;
            WebcamFrameHub? preparedCamera=null;
            bool NeedsWebcam()=>settings.CaptureTarget=="Webcam"||
                B("Webcam")&&EffectiveMode!="소리만"&&settings.CaptureTarget!="Audio";
            bool waited=false;
            if(NeedsWebcam())
            {
                long deadline=Environment.TickCount64+5000;
                Task<WebcamFrameHub>? cameraInput=null;
                (string Device,string Format,string Tools,Size Area,int Fps,int Width,int Height,bool KeepAspect)? cameraOptions=null;
                while(NeedsWebcam())
                {
                    var release=PendingSettingsWebcamRelease(settings.WebcamDevice);
                    bool openingCamera=false;
                    if(release.IsCompletedSuccessfully)
                    {
                        // Screen recordings already open their companion on a worker.
                        if(settings.CaptureTarget!="Webcam"||RecordingSessionFactory is not null)break;
                        var requested=(settings.WebcamDevice,settings.WebcamFormat,settings.ToolsFolder,settings.Area.Size,
                            N("Fps"),settings.WebcamSize,settings.WebcamHeightSize,settings.WebcamKeepAspect);
                        if(cameraOptions!=requested)
                        {
                            cameraOptions=requested;
                            var cameraSettings=settings.Snapshot();cameraSettings.Fps=cameraOptions.Value.Fps;
                            cameraInput=webcamLive.PrepareRecordingInput(cameraSettings,retry:true);
                        }
                        if(cameraInput!.IsCompleted){preparedCamera=await cameraInput;break;}
                        release=cameraInput;openingCamera=true;
                    }
                    long remaining=deadline-Environment.TickCount64;
                    if(!openingCamera&&remaining<=0)throw new TimeoutException();
                    // Recheck the live options even if the old device never releases.
                    waited=true;
                    await Task.WhenAny(release,Task.Delay(openingCamera?50:(int)Math.Min(50,remaining)));
                    if(closingMain||Disposing||IsDisposed||SelectionChanged())return;
                }
                if(!CanRecordWithMenuOpen||activeEncoderSettings?.ToolsUpdating==true)return;
            }
            // A display change may have arrived while releasing the camera or checking tools.
            if(gpuChangePending)await VerifyRecordingGpu();
            if(closingMain||Disposing||IsDisposed)return;
            // Audio/encoder checks and camera release can all yield to the UI.
            // Never substitute the foreground window at the end of those waits.
            if(SelectionChanged())return;
            if(game.HasValue!=IsAutoGameMode||game is {} expected&&!MatchesGameSelection(expected))
            {
                SetStatus(L.T("delay.cancelled"),showDialog:false);
                return;
            }
            if(capturingScreenshot){DeferRecordingStart(skipDelay,game,targetRevision);return;}
            if(waited)
            {
                ResolveDynamicRecordingTarget();
                if(RestoreMissingTargetWindow())return;
                if(settings.CaptureTarget=="Webcam")((CheckBox)inputs["Webcam"]).Checked=true;
            }
            var fileNameDialog=activeEncoderSettings is {IsDisposed:false,Disposing:false,Visible:true,SettingsReady:true} open?open:null;
            openDraft=advancedRecordingDraft;
            if(openDraft is not null)
            {
                previousAdvanced=SelectedEncoderSettings();var currentOptions=openDraft.Read();
                openDraft.Preparing(currentOptions);
            }
            SynchronizeDrawingBeforeRecording();
            targetMenu.Close();windowHighlight.Clear();
            if(openDraft is not null)
            {
                AdvancedRecordingDraft.Copy(openDraft.Read(),settings);UpdateEncoderChoice();
            }
            if(NoRecording||SelectionChanged())return;
            ReadSettings();if(settings.CaptureTarget=="GameWindow")D3D12GameSource.Validate(settings);HdrRecordingOptions.Validate(settings);RegisterKeys();EnsureStorageBeforeRecording();screenshotCapture.ReleaseSession();recordingSizeNotice="";area.RecordingSizeNotice="";status.Font=Font;
            if(fileNameDialog?.ReadFileNameDraft() is {} pendingNames)
            {
                previousFileNames=EncoderSettingsForm.FileNameDraft.Current(settings);
                pendingNames.Apply(settings);
            }
            session?.Dispose();session=RecordingSessionFactory?.Invoke(settings)??(settings.CaptureTarget=="Webcam"?new WebcamOnlySession(settings,s=>preparedCamera?.Subscribe()??webcamLive.Acquire(s)):settings.EncodingMode=="Direct"&&settings.Mode!="소리만"?new DirectRecordingSession(settings,()=>DirectRecordingSession.CreateFrameSource(settings),webcamFactory:webcamLive.Acquire,allowGpuMemory:true):new RecordingSession(settings,(s,p)=>new AudioCaptureSession(s,p),webcamLive.Acquire));
            var current=session;
            session.Message+=m=>Ui(()=>HandleRecordingMessage(current,m));
            session.Completed+=(ok,message)=>Ui(()=>{if(ReferenceEquals(session,current))RecordingCompleted(ok,message);});
            RememberRecordingTarget();
            recordingCompletionPending=true;
            CloseRecordingDeviceMenus();
            RefreshRecordingOutputControls();
            if(current is WebcamOnlySession webcamOnly)
            {
                audioDeviceControls=(inputs["InputDevice"].Enabled,inputs["OutputDevice"].Enabled);
                inputs["InputDevice"].Enabled=inputs["OutputDevice"].Enabled=false;
                RefreshLiveAudioControls();
                await webcamOnly.StartAsync();
            }
            else current.Start();
            if(closingMain||Disposing||IsDisposed)return;
            started=true;
            if(previousFileNames is not null){if(fileNameDialog is {IsDisposed:false,Disposing:false})fileNameDialog.FileNamesApplied();MarkSettingsChanged();}
            if(openDraft is not null){MarkSettingsChanged();openDraft.Started();activeEncoderSettings?.HdrPlusTiming.UpdateShared(settings.Hdr10PlusTiming);}
            if(!current.Active)return;
            UpdateRecordingSizeNotice();recordingMonitor=null;UpdateRecordingVisual();messageHistory.Append("",L.T("recording.started"));foreach(var c in inputs.Values)c.Enabled=false;RefreshLiveAudioControls();
        }
        finally{
            if(!started)recordingCompletionPending=false;
            if(!started)previousFileNames?.Apply(settings);
            if(!started&&previousAdvanced is not null)
            {
                AdvancedRecordingDraft.Copy(previousAdvanced,settings);
                if(!closingMain&&!Disposing&&!IsDisposed){openDraft?.Finished();UpdateEncoderChoice();}
            }
            preparingRecording=false;
            if(!closingMain&&!Disposing&&!IsDisposed)
            {
                if(!started)
                {
                    ReleaseUnusedRecordingWebcam();
                    if(audioDeviceControls is {} enabled)
                    {
                        inputs["InputDevice"].Enabled=enabled.Input;
                        inputs["OutputDevice"].Enabled=enabled.Output;
                    }
                    UpdateRecordingVisual();
                }
                else
                {
                    RefreshLiveAudioControls();
                    LockOpenSettings(session?.Active==true||session?.Finalizing==true);RefreshRecordingPresetButtons();
                }
            }
        }
    }
    void Ui(Action action)
    {
        if(closingMain||Disposing||IsDisposed)return;
        if(InvokeRequired)
        {
            try{BeginInvoke(()=>{if(!closingMain&&!Disposing&&!IsDisposed)action();});}
            catch(InvalidOperationException) when(closingMain||Disposing||IsDisposed){}
        }
        else action();
    }
    internal bool StatusNeedsDetails(string text)=>text.Contains('\n')||text.Contains('\r')||TextRenderer.MeasureText(text,Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPadding).Width>status.Width;
    internal void RecordingCompleted(bool ok,string message)
    {
        recordingCompletionPending=false;
        ReleaseUnusedRecordingWebcam();
        advancedRecordingDraft?.Finished();
        ClearRecordingWarning();
        if(!ok)message=message.TrimEnd('\r','\n')+Environment.NewLine+Environment.NewLine+L.T("recovery.failureHint");
        UpdateRecordingVisual();foreach(var c in inputs.Values)c.Enabled=true;UpdateTargetControls();Try(ApplyDisplayChoice);
        if(!ok&&session is WebcamOnlySession {WebcamFailure:not null})
        {
            webcamLive.HideFrame();
            ShowRecordingWarning(L.T("ui.104"),message);
            return;
        }
        bool cleanupWarning=ok&&message.Contains("\n"+L.T("recording.cleanupWarning")+"\n",StringComparison.Ordinal);
        SetStatus((storageStopNotice.Length>0?storageStopNotice+"\n":"")+(ok?L.T("ui.102")+message:message),ok?L.T("ui.103"):L.T("ui.104"),!ok,showDialog:!ok||cleanupWarning);statusRecordingResult=ok;if(ok)status.Cursor=Cursors.Hand;
    }
    bool statusPassive,statusRecordingResult;
    internal void SetStatus(string message,string? title=null,bool forceDialog=false,bool showDialog=true,bool passive=false)
    {
        title??=L.T("ui.063");messageHistory.Append(title,message);
        if(session?.Active==true)
        {
            if(showDialog&&(forceDialog||StatusNeedsDetails(message)))
            {
                ShowRecordingWarning(title,message);
                return;
            }
            if(recordingWarning is not null){status.Text=RecordingStatusLine(recordingWarning);return;}
        }
        if(ShowRecordingSizeNotice(message,title,forceDialog,showDialog))return;
        statusDetails=message;statusPassive=passive;statusRecordingResult=false;
        status.Text=RecordingStatusLine(message);
        bool details=StatusNeedsDetails(message);status.Cursor=details&&!passive?Cursors.Hand:Cursors.Default;
        if(showDialog&&!preview&&(details||forceDialog))ShowHotkeyNotice(title,message);
    }
    void Try(Action action){try{action();}catch(Exception e){SetStatus(e.Message,L.T("ui.105"),true);}}
    protected override void WndProc(ref System.Windows.Forms.Message m)
    {
        // WM_DISPLAYCHANGE / WM_DEVICECHANGE. Check the actual adapter list after the message burst.
        if(m.Msg is 0x007E or 0x0219)gpuChangePending=true;
        if(m.Msg==0x001C)UpdatePrintScreenActivation(m.WParam!=IntPtr.Zero); // WM_ACTIVATEAPP
        if(HandleMoveOnlyOwnerMessage(ref m))return;
        if(m.Msg==ObservedKeyMessage){HandleObservedKey(m.WParam.ToInt32(),m.LParam.ToInt32());return;}if(m.Msg==0x219)QueueWebcamRefresh();if(m.Msg==0x312&&!settings.AllowOverlappingHotkeys&&!settings.PassGlobalHotkeys&&hotkeys.Contains(m.WParam.ToInt32()))ShortcutMenuMask.SuppressAlt((uint)(m.LParam.ToInt64()&0xFFFF));if(m.Msg==0x312&&CanInvokeGlobalShortcut(m.WParam.ToInt32())){switch(m.WParam.ToInt32()){case 1:ToggleRecording();break;case 2:Try(()=>{session?.TogglePause();UpdateRecordingVisual();});break;case 3:ToggleArea();break;case 4:RequestScreenshot();break;case 5:RequestIndependentScreenshot(false);break;case 6:RequestIndependentScreenshot(true);break;case 7:RequestActiveWindowScreenshot();break;case 19:ToggleWebcamLivePreview();break;case 20:ToggleMouseEffectDisplay();break;case SharedOverlayPreviewShortcutId:ToggleMouseEffectDisplay();ToggleWebcamLivePreview();break;case 21:InvokeGlobalTargetAction(11);break;case 23:InvokeGlobalTargetAction(12);break;case 24:InvokeGlobalTargetAction(13);break;case 25:InvokeGlobalTargetAction(14);break;case 26:InvokeGlobalTargetAction(15);break;case 27:InvokeGlobalTargetAction(16);break;case 29:InvokeGlobalTargetAction(17);break;case 32:InvokeGlobalTargetAction(18);break;case 33:InvokeGlobalTargetAction(19);break;case 34:InvokeGlobalTargetAction(20);break;case NoRecordingShortcutId:InvokeGlobalTargetAction(21);break;case AudioFlacShortcutId:InvokeGlobalTargetAction(22);break;case FullScreenScreenshotShortcutId:RequestFullScreenScreenshot();break;case DirectXScreenshotShortcutId:RequestDirectXScreenshot();break;case RegionCropShortcutId:RequestRegionCropScreenshot();break;default:if(m.WParam.ToInt32() is >=8 and <=18)InvokeGlobalTargetAction(m.WParam.ToInt32()-8);break;}}base.WndProc(ref m);}
    void SaveProfileForExit(){activeEncoderSettings?.RememberWindowSize();ReadSettingsCore(save:true);}
    void HandleClosing(object? sender,FormClosingEventArgs e)
    {
        if(recoveryDialogOpen&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;return;}
        if(capturingScreenshot||screenshotSaves.PendingCount>0){e.Cancel=true;SetStatus(L.T("screenshot.wait"),showDialog:false);return;}
        if(TargetBusy){e.Cancel=true;HelpService.ShowText(this,Text,L.T("ui.106"));return;}
        if(!ResetRequested&&!preview){try{SaveProfileForExit();}catch(Exception error){e.Cancel=true;SetStatus(error.Message,forceDialog:true);return;}}
        if(ResetRequested)settings.Save();
    }
    protected override void Dispose(bool disposing)
    {
        try
        {
            if(disposing&&!closingMain)
            {
                closingMain=true;
                timer.Dispose();storageTimer.Dispose();targetTimer.Dispose();
                recordingDelayTimer.Stop();webcamLiveTimer.Stop();textPreviewTimer.Stop();mouseEffectTimer.Stop();
                var current=session;session=null;
                try{current?.Dispose();}
                finally
                {
                    activeEncoderSettings?.Close();shortcutDialog?.Close();SuspendObservedKeys();keyObserver?.Dispose();
                    if(IsHandleCreated)foreach(var id in hotkeys)Native.UnregisterHotKey(Handle,id);
                    hotkeys.Clear();Application.RemoveMessageFilter(wheelFilter);
                    area.Dispose();webcamLive.Dispose();webcamRefresh.Dispose();
                    captureSound.Dispose();previewSound.Dispose();recordHint.Dispose();help.Dispose();targetMenu.Dispose();
                    windowHighlight.Dispose();recordingNoticeFont?.Dispose();foreach(var image in targetImages.Values)image.Dispose();
                }
            }
        }
        finally{base.Dispose(disposing);}
    }
}

