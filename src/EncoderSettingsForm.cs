namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm : Form
{
    internal Action<RecoveryForm,Form>? ShowRecoveryRequested;
    readonly Settings settings;
    internal bool RecordingBusy;internal bool ResetRequested;internal Func<bool>? ConfirmReset;
    internal readonly LiveNumericUpDown AreaArrowInitialDelay=new(){Minimum=1,Maximum=5000,Width=100},AreaArrowRepeatDelay=new(){Minimum=1,Maximum=1000,Width=100},RegionArrowInitialDelay=new(){Minimum=1,Maximum=5000,Width=100},RegionArrowRepeatDelay=new(){Minimum=1,Maximum=1000,Width=100};
    internal const int ToolsTabIndex=8;
    internal readonly TabControl Tabs=new(){Dock=DockStyle.Fill};
    internal readonly FlowLayoutPanel[] Pages=new FlowLayoutPanel[5];
    readonly HelpService help=new();
    internal readonly RadioButton AudioAfter=new(){Appearance=Appearance.Button,AutoSize=true,MinimumSize=new Size(100,32),TextAlign=ContentAlignment.MiddleCenter},AudioDuring=new(){Appearance=Appearance.Button,AutoSize=true,MinimumSize=new Size(100,32),TextAlign=ContentAlignment.MiddleCenter};
    internal readonly HdrPlusTimingEditor HdrPlusTiming;
    internal readonly LiveNumericUpDown WindowMenuFontPoints=new(){Minimum=6,Maximum=48,Width=76};
    internal readonly CheckBox UseRecordingCountdown=new(){AutoSize=true};
    internal readonly CheckBox ExcludeMainWindow=new(){AutoSize=true,MaximumSize=new Size(560,0)};
    internal readonly CheckBox IncludeAreaWindowInScreenshots=new(){AutoSize=true};
    internal readonly ComboBox QueueMode=new AppComboBox(){Width=180,DropDownStyle=ComboBoxStyle.DropDownList};
    internal readonly LiveNumericUpDown StopFreeSpaceMB=new(){Width=120,Minimum=1,Maximum=1048576,Increment=50};
    internal readonly LiveNumericUpDown MemoryMB=new(){Width=120,Minimum=EncoderQueuePlan.MinimumMemoryMB,Maximum=EncoderQueuePlan.MaximumMemoryMB,Increment=16};
    internal readonly Label Estimate=new(){AutoSize=true,MaximumSize=new Size(590,0)};
    internal readonly Button Save=new(){AutoSize=true};
    internal readonly RadioButton ScreenshotNormal=new(){Appearance=Appearance.Button,AutoSize=true,TextAlign=ContentAlignment.MiddleCenter,MinimumSize=new Size(80,32)},ScreenshotSpeed=new(){Appearance=Appearance.Button,AutoSize=true,TextAlign=ContentAlignment.MiddleCenter,MinimumSize=new Size(100,32)};
    internal readonly LiveNumericUpDown ScreenshotQueueMemory=new(){Width=120,Minimum=16,Maximum=4096,Increment=16};
    internal readonly ComboBox ScreenshotFormat=new AppComboBox(){Width=160,DropDownStyle=ComboBoxStyle.DropDownList};
    internal readonly QualityPicker ScreenshotQuality;
    internal readonly TrackBar ScreenshotQualitySlider=new(){Minimum=1,Maximum=100,AutoSize=false,Width=175,Height=28,TickStyle=TickStyle.None};
    internal readonly ComboBox ScreenshotSubsampling=new AppComboBox(){Width=160,DropDownStyle=ComboBoxStyle.DropDownList};
    bool syncingScreenshotQuality;
    int lastScreenshotQuality;
    readonly FormWheelFilter wheelFilter;
    (bool AudioDuring,int QueueFrames,int QueueMemory,bool WebcamSeparate) presetOptionBaseline;
    sealed record Choice(int Frames){public override string ToString()=>Frames==0?L.T("queue.auto"):L.T("queue.frames",Frames);}
    internal EncoderSettingsForm(Settings settings,string? recordingExtension=null,bool deferInitialization=false)
    {
        SuspendLayout();Tabs.SuspendLayout();
        var preparedThemes=Task.Run(()=>ThemeFiles.List());
        MaximizeBox=false;
        HdrPlusTiming=new(settings.Hdr10PlusTiming);
        this.settings=settings;
        presetOptionBaseline=SharedPresetOptions();
        recordingNameExtension=recordingExtension;Text=L.T("settings.title");Font=new Font("맑은 고딕",10);StartPosition=FormStartPosition.CenterParent;var work=Screen.FromPoint(Cursor.Position).WorkingArea;Size=new Size(660,Math.Clamp(settings.SettingsWindowHeight,Math.Min(420,work.Height),work.Height));MinimumSize=new Size(570,Math.Min(420,work.Height));ShowInTaskbar=false;
        ScreenshotQuality=new QualityPicker(settings.ScreenshotQuality,1,finerHighValues:true);lastScreenshotQuality=settings.ScreenshotQuality;
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(16)};Controls.Add(Tabs);
        panel.SuspendLayout();Pages[0]=panel;
        foreach(int i in new[]{0,1,2,3}){if(i>0){Pages[i]=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(16)};Pages[i].SuspendLayout();}var page=new TabPage(L.T(new[]{"tabs.recording","tabs.screenshot","tabs.names","tabs.tools"}[i]));page.Controls.Add(Pages[i]);Tabs.TabPages.Add(page);}
        webcamPage=new TabPage(L.T("tabs.webcam"));Tabs.TabPages.Insert(2,webcamPage);
        mousePage=new TabPage(L.T("tabs.mouse")){Name="mouseTab"};Tabs.TabPages.Insert(3,mousePage);
        textPage=new TabPage(L.T("tabs.text")){Name="textTab"};Tabs.TabPages.Insert(4,textPage);
        fpsPage=new TabPage(L.T("fps.title")){Name="fpsTab"};Tabs.TabPages.Insert(5,fpsPage);
        DrawingPage=new TabPage(L.T("tabs.drawing")){Name="drawingTab"};Tabs.TabPages.Insert(6,DrawingPage);
        AppearancePage=new TabPage(L.T("tabs.appearance")){Name="appearanceTab"};Tabs.TabPages.Add(AppearancePage);
        OtherPage=new TabPage(L.T("tabs.other")){Name="otherSettingsTab"};Tabs.TabPages.Add(OtherPage);
        FlowLayoutPanel Row(string label){var row=new FlowLayoutPanel{AutoSize=true,MaximumSize=new Size(600,0),WrapContents=true};row.Controls.Add(new Label{Text=label,Width=230,Height=32,TextAlign=ContentAlignment.MiddleLeft});panel.Controls.Add(row);return row;}
        var resetHeader=new Panel{Name="resetSettingsHeader",Height=Font.Height+30,Width=590,Margin=Padding.Empty};
        var reset=new Button{Name="resetAllSettings",Text=L.T("settings.resetAll"),AutoSize=true};
        var resetTab=ResetButton("recording",ResetRecordingTab);
        var countdownRow=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false};
        UseRecordingCountdown.Text=L.T("delay.useCounter");
        UseRecordingCountdown.Checked=settings.UseRecordingCountdown;
        countdownRow.Controls.Add(UseRecordingCountdown);
        help.Add(countdownRow,"recording_countdown",L.T("delay.useCounter"),L.T("delay.useCounterHelp"));
        var exclusionRow=new FlowLayoutPanel{AutoSize=true,WrapContents=true};
        ExcludeMainWindow.Font=new Font(Font,FontStyle.Bold);ExcludeMainWindow.Text=L.T("captureExclusion.label");ExcludeMainWindow.Checked=settings.ExcludeMainWindowFromCapture;exclusionRow.Controls.Add(ExcludeMainWindow);
        help.Add(exclusionRow,"main_capture_exclusion",L.T("captureExclusion.label"),L.T("captureExclusion.summary"));
        foreach(var (row,check) in new[]{(countdownRow,UseRecordingCountdown),(exclusionRow,ExcludeMainWindow)})
        {
            var helpButton=row.Controls.OfType<Button>().Single();
            helpButton.Margin=new Padding(helpButton.Margin.Left,0,helpButton.Margin.Right,0);
            check.Margin=new Padding(check.Margin.Left,Math.Max(0,(helpButton.Height-check.PreferredSize.Height)/2),check.Margin.Right,0);
        }
        ShowWindowsAutomaticEncoding.Text=L.T("encoder.showAutomatic");ShowWindowsAutomaticEncoding.Checked=settings.ShowWindowsAutomaticEncoding;
        IncludeAreaWindowInScreenshots.Text=L.T("captureExclusion.includeAreaScreenshot");
        IncludeAreaWindowInScreenshots.Checked=settings.IncludeAreaWindowInScreenshots;
        InitializeSettingsSearch(resetHeader);
        resetHeader.Controls.AddRange([reset,resetTab,ShowWindowsAutomaticEncoding,countdownRow,exclusionRow,IncludeAreaWindowInScreenshots]);
        bool placingReset=false;
        void PlaceReset()
        {
            if(placingReset)return;
            placingReset=true;
            try
            {
                reset.Size=reset.PreferredSize;reset.Location=new(Math.Max(0,resetHeader.ClientSize.Width-reset.Width),0);
                resetTab.Size=resetTab.PreferredSize;resetTab.Location=new(Math.Max(0,reset.Left-40-resetTab.Width),0);
                int searchBottom=PlaceSettingsSearch(resetTab,reset);
                ShowWindowsAutomaticEncoding.Location=new(21,searchBottom);
                ShowWindowsAutomaticEncoding.MaximumSize=new(resetHeader.ClientSize.Width-24,0);
                countdownRow.Location=new(3,ShowWindowsAutomaticEncoding.Top+ShowWindowsAutomaticEncoding.PreferredSize.Height);
                exclusionRow.Location=new(3,countdownRow.Bottom);
                exclusionRow.MaximumSize=new(resetHeader.ClientSize.Width-6,0);
                ExcludeMainWindow.MaximumSize=new(resetHeader.ClientSize.Width-46,0);
                exclusionRow.PerformLayout();
                IncludeAreaWindowInScreenshots.MaximumSize=new(resetHeader.ClientSize.Width-6,0);
                IncludeAreaWindowInScreenshots.Location=new(6,exclusionRow.Bottom+2);
                resetHeader.Height=IncludeAreaWindowInScreenshots.Bottom+4;
            }
            finally{placingReset=false;}
        }
        resetHeader.Layout+=(_,_)=>PlaceReset();settingsSearchResults.SizeChanged+=(_,_)=>PlaceReset();countdownRow.SizeChanged+=(_,_)=>PlaceReset();exclusionRow.SizeChanged+=(_,_)=>PlaceReset();PlaceReset();panel.Controls.Add(resetHeader);
        reset.Click+=(_,_)=>{if(ConfirmReset?.Invoke()??HelpService.Confirm(this,L.T("settings.resetAll"),L.T("settings.resetConfirm"))){ResetRequested=true;DialogResult=DialogResult.Retry;Close();}};
        var windowFontRow=new Panel{Name="windowMenuFontRow",Width=590,Height=Font.Height*2+10};panel.Controls.Add(windowFontRow);
        var windowFontLabel=new Label{Text=L.T("windowMenu.fontSize"),Font=new Font(Font,FontStyle.Bold),Width=215,Height=Font.Height*2+8,Location=new Point(3,-3),TextAlign=ContentAlignment.MiddleLeft};windowFontRow.Controls.Add(windowFontLabel);
        windowFontLabel.Width=windowFontLabel.Text.ReplaceLineEndings("\n").Split('\n').Max(line=>TextRenderer.MeasureText(line,windowFontLabel.Font).Width)+2;
        WindowMenuFontPoints.Value=settings.WindowMenuFontPoints;WindowMenuFontPoints.Location=new Point(windowFontLabel.Right+6,3);windowFontRow.Controls.Add(WindowMenuFontPoints);
        var windowFontUnit=new Label{Text="pt",AutoSize=true,Location=new Point(WindowMenuFontPoints.Right+4,7)};windowFontRow.Controls.Add(windowFontUnit);
        int windowFontNoteLeft=windowFontUnit.Right+8;windowFontRow.Controls.Add(new Label{Text=L.T("windowMenu.defaultNote"),AutoSize=true,MaximumSize=new Size(Math.Max(140,windowFontRow.Width-windowFontNoteLeft-10),0),Location=new Point(windowFontNoteLeft,7)});
        AudioAfter.Text=L.T("audio.timingAfter");AudioDuring.Text=L.T("audio.timingDuring");AudioDuring.Checked=settings.AudioCompressionTiming=="During";AudioAfter.Checked=!AudioDuring.Checked;
        var audioRow=Row(L.T("audio.timing"));audioRow.Name="audioTimingRow";audioRow.Margin=new Padding(audioRow.Margin.Left,audioRow.Margin.Top+10,audioRow.Margin.Right,audioRow.Margin.Bottom);audioRow.Controls.OfType<Label>().Single().Font=new Font(Font,FontStyle.Bold);
        audioRow.Controls.OfType<Label>().Single().Width=TextRenderer.MeasureText(L.T("audio.timing"),audioRow.Controls.OfType<Label>().Single().Font).Width+(230-TextRenderer.MeasureText(L.T("audio.timing"),audioRow.Controls.OfType<Label>().Single().Font).Width)/2-20;
        var audioButtons=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty};audioButtons.Controls.AddRange(new Control[]{AudioDuring,AudioAfter});audioRow.Controls.Add(audioButtons);help.Add(audioRow,"audio_compression",L.T("audio.timing"),L.T("audio.timingSummary"));foreach(Control c in audioButtons.Controls)c.Margin=new Padding(1,3,2,3);audioButtons.Margin=new Padding(1,0,0,0);audioRow.Controls.OfType<Label>().Single().Margin=new Padding(3,3,1,3);audioRow.Controls.OfType<Button>().Single().Margin=new Padding(1,3,3,3);
        panel.Controls.Add(HdrPlusTiming);
        panel.Controls.Add(new Label{Name="storageHeading",Text=L.T("storage.label"),Font=new Font(Font,FontStyle.Bold),Margin=new Padding(3,Font.Height+8,3,3),AutoSize=true,MaximumSize=new Size(570,0)});
        StopFreeSpaceMB.Value=settings.StopFreeSpaceMB;
        var spaceRow=new FlowLayoutPanel{AutoSize=true};spaceRow.Controls.Add(StopFreeSpaceMB);spaceRow.Controls.Add(new Label{Text="MB",AutoSize=true,Margin=new Padding(3,8,3,0)});help.Add(spaceRow,"storage_space",L.T("storage.title"),L.T("storage.summary"));panel.Controls.Add(spaceRow);
        QueueMode.Items.Add(new Choice(0));QueueMode.Items.AddRange(EncoderQueuePlan.ManualFrames.Select(n=>(object)new Choice(n)).ToArray());
        QueueMode.SelectedItem=QueueMode.Items.Cast<Choice>().Single(c=>c.Frames==settings.EncoderQueueFrames);
        var queueRow=Row(L.T("queue.label"));queueRow.Controls.OfType<Label>().Single().Font=new Font(Font,FontStyle.Bold);queueRow.Margin=new Padding(3,Font.Height+3,3,3);queueRow.Controls.Add(QueueMode);help.Add(queueRow,"encoding_queue",L.T("queue.label"),L.T("queue.summary"));
        MemoryMB.Value=settings.EncoderQueueMemoryMB;var memoryRow=Row(L.T("queue.memory"));memoryRow.Controls.Add(MemoryMB);memoryRow.Controls.Add(new Label{Text="MB",AutoSize=true,Margin=new Padding(3,8,3,0)});help.Add(memoryRow,"queue_memory",L.T("queue.memory"),L.T("queue.memorySummary"));
        panel.Controls.Add(Estimate);panel.Controls.Add(new Label{Text=L.T("queue.directOnly"),AutoSize=true,MaximumSize=new Size(590,0)});
        AddArrowTiming(panel,AreaArrowInitialDelay,AreaArrowRepeatDelay,settings.AreaArrowInitialDelayMs,settings.AreaArrowRepeatDelayMs,"arrows.area");
        var recoveryRow=new FlowLayoutPanel{AutoSize=true,MaximumSize=new Size(600,0),Margin=new Padding(3,5,3,3)};
        var recoveryButton=new Button{Text=L.T("recovery.title"),AutoSize=true};recoveryButton.Click+=(s,e)=>{try{using var dialog=new RecoveryForm(settings.OutputFolder,toolsSettings:settings.Snapshot());if(ShowRecoveryRequested is {} show)show(dialog,this);else dialog.ShowDialog(this);}catch(Exception error){HelpService.ShowText(this,L.T("recovery.title"),error.Message);}};
        recoveryRow.Controls.Add(recoveryButton);help.Add(recoveryRow,"recording_recovery",L.T("recovery.title"),L.T("recovery.summary"));panel.Controls.Add(recoveryRow);
        panel.Controls.Add(new Panel{Name="recordingEndSpacer",Width=1,Height=Font.Height+24,Margin=Padding.Empty,TabStop=false});
        QueueSettingsSection(()=>{
        panel=Pages[1];
        InitializeScreenshotResetHeader(panel);
        ScreenshotFormat.Items.AddRange(new object[]{"PNG","JPG"});ScreenshotFormat.SelectedItem=settings.ScreenshotFormat;
        var formatRow=Row(L.T("screenshot.format"));
        ScreenshotFormat.Visible=false;ScreenshotFormat.TabStop=false;formatRow.Controls.Add(ScreenshotFormat);
        foreach(string format in new[]{"PNG","JPG"})
        {
            var choice=new RadioButton{Text=format,Appearance=Appearance.Button,TextAlign=ContentAlignment.MiddleCenter,Size=new Size(78,32),Margin=new Padding(1,3,3,3),Checked=ScreenshotFormat.SelectedItem?.ToString()==format};
            choice.CheckedChanged+=(_,_)=>{if(choice.Checked)ScreenshotFormat.SelectedItem=format;};
            ScreenshotFormat.SelectedIndexChanged+=(_,_)=>choice.Checked=ScreenshotFormat.SelectedItem?.ToString()==format;
            ScreenshotFormat.EnabledChanged+=(_,_)=>choice.Enabled=ScreenshotFormat.Enabled;
            formatRow.Controls.Add(choice);
        }
        help.Add(formatRow,"screenshot_settings",L.T("screenshot.settings"),L.T("screenshot.summary"));
        InitializeJpegOptions(Row);
        var qualityRow=Row(L.T("screenshot.quality"));jpegRows.Add(qualityRow);qualityRow.Controls.Add(ScreenshotQuality);qualityRow.Controls.Add(ScreenshotQualitySlider);help.Add(qualityRow,"screenshot_quality",L.T("screenshot.quality"),L.T("screenshot.qualitySummary"));
        AddJpegAdvancedRows(Row);
        ScreenshotSubsampling.Items.AddRange(new object[]{"4:4:4","4:2:2","4:2:0"});ScreenshotSubsampling.SelectedItem=settings.ScreenshotSubsampling switch{422=>"4:2:2",420=>"4:2:0",_=>"4:4:4"};
        var samplingRow=Row(L.T("screenshot.subsampling"));jpegRows.Add(samplingRow);samplingRow.Controls.Add(ScreenshotSubsampling);help.Add(samplingRow,"jpeg_subsampling",L.T("screenshot.subsampling"),L.T("screenshot.subsamplingSummary"));
        ScreenshotQueueMemory.Value=settings.ScreenshotQueueMemoryMB;var saveQueueRow=Row(L.T("screenshot.queueMemory"));saveQueueRow.Controls.OfType<Label>().Single().AutoSize=true;saveQueueRow.Controls.OfType<Label>().Single().MaximumSize=new Size(350,0);saveQueueRow.Controls.Add(ScreenshotQueueMemory);saveQueueRow.Controls.Add(new Label{Text="MB",AutoSize=true,Margin=new Padding(3,8,3,0)});help.Add(saveQueueRow,"screenshot_queue",L.T("screenshot.queueMemory"),L.T("screenshot.queueSummary"));
        ScreenshotNormal.Text=L.T("screenshot.normal");ScreenshotSpeed.Text=L.T("screenshot.speed");ScreenshotSpeed.Checked=settings.ScreenshotProcessingMode=="Speed";ScreenshotNormal.Checked=!ScreenshotSpeed.Checked;
        var processingRow=Row(L.T("screenshot.processing"));processingRow.Name="screenshotProcessingRow";processingRow.Controls.OfType<Label>().Single().Font=new Font(Font,FontStyle.Bold);
        var processingButtons=new FlowLayoutPanel{AutoSize=true,Margin=Padding.Empty,WrapContents=false};processingButtons.Controls.AddRange(new Control[]{ScreenshotNormal,ScreenshotSpeed});processingRow.Controls.Add(processingButtons);help.Add(processingRow,"screenshot_processing",L.T("screenshot.processing"),L.T("screenshot.processingSummary"));
        InitializeAutoCropSettings(panel);
        AddArrowTiming(panel,RegionArrowInitialDelay,RegionArrowRepeatDelay,settings.RegionArrowInitialDelayMs,settings.RegionArrowRepeatDelayMs,"arrows.region");
        NumericInputBehavior.Chain(AutoCropTolerance,AutoCropMinimumPercent,RegionArrowInitialDelay,RegionArrowRepeatDelay);
        panel.Controls.Add(new Panel{Name="screenshotEndSpacer",Width=1,Height=Font.Height+16,Margin=Padding.Empty,TabStop=false});
        ScreenshotFormat.SelectedIndexChanged+=(s,e)=>{RefreshScreenshotOptions();RefreshEstimate();};
        ScreenshotQuality.TextChanged+=(s,e)=>{RefreshScreenshotOptions();RefreshEstimate();};
        ScreenshotQualitySlider.ValueChanged+=(s,e)=>{if(!syncingScreenshotQuality)ScreenshotQuality.Value=ScreenshotQualitySlider.Value;};
        RefreshScreenshotOptions();
        Pages[1].ResumeLayout(true);
        screenshotSettingsReady=true;
        });
        QueueSettingsSection(()=>{panel=Pages[2];InitializeNameSettings(panel);
        panel.Controls.Add(new Panel{Name="settingsEndSpacer",Width=1,Height=Font.Height+16,Margin=Padding.Empty,TabStop=false});
        Pages[2].ResumeLayout(true);});
        QueueSettingsSection(()=>{InitializeToolSettings(Pages[3]);Pages[3].ResumeLayout(true);});
        QueueSettingsSection(InitializeWebcamSettings);QueueSettingsSection(InitializeMouseSettings);QueueSettingsSection(InitializeTextSettings);QueueSettingsSection(InitializeFpsSettings);
        QueueSettingsSection(()=>InitializeThemeSettings(AppearancePage,preparedThemes));
        var cancel=new Button{Text=L.T("settings.cancel"),DialogResult=DialogResult.Cancel};Save.Text=L.T("settings.saveEnter");
        cancel.Click+=(_,_)=>Close();Controls.Add(BuildSeparatedFooter(Save,cancel));AcceptButton=Save;CancelButton=cancel;
        QueueSettingsSection(InitializeDrawingAndOtherSettings);
        QueueSettingsSection(InitializeRecordingOptions);
        InitializeSettingsWindowSize();
        QueueSettingsSection(()=>{InitializeTabResets();PreviewTheme();});
        if(settings.Language=="en-US")
        {
            Tabs.Multiline=true;
            Width=Math.Min(work.Width,InitialSettingsWidth);
        }
        Save.Click+=(s,e)=>SaveValues();QueueMode.SelectedIndexChanged+=(s,e)=>RefreshEstimate();MemoryMB.ValueChanged+=(s,e)=>RefreshEstimate();RefreshEstimate();
        Shown+=(s,e)=>
        {
            ActiveControl=null;
            ScreenshotQuality.SelectionStart=ScreenshotQuality.Text.Length;ScreenshotQuality.SelectionLength=0;
        };
        Tabs.SelectedIndexChanged+=(s,e)=>{if(IsHandleCreated)BeginInvoke(new Action(()=>{if(!ScreenshotQuality.Focused){ScreenshotQuality.SelectionStart=ScreenshotQuality.Text.Length;ScreenshotQuality.SelectionLength=0;}}));};
        Activated+=(s,e)=>RefreshEstimate();
        wheelFilter=new FormWheelFilter(this,SettingsScrollPanel,focusedSlider:SettingsWheelSlider,scrollOverride:ScrollSettingsSearchResults);Application.AddMessageFilter(wheelFilter);themeStyler=new(this);themeStyler.ApplySettingsDefaults();
        Pages[0].ResumeLayout(true);
        Tabs.ResumeLayout(true);ResumeLayout(true);StartSettingsSections(deferInitialization);
    }
    ScrollableControl? SettingsScrollPanel()
    {
        var tab=Tabs.SelectedTab;
        if(tab==fpsPage)return FpsEditor;
        if(tab==textPage)return TextEditor;
        if(tab==webcamPage)return Pages[4];
        if(tab==mousePage)return MouseEditor.Parent as ScrollableControl;
        return tab?.Controls.OfType<ScrollableControl>().FirstOrDefault(panel=>panel.AutoScroll);
    }
    TrackBar? SettingsWheelSlider()
    {
        var tab=Tabs.SelectedTab;
        if(tab==Pages[1].Parent)return new[]{ScreenshotQualitySlider,AutoCropToleranceSlider,AutoCropMinimumSlider}.FirstOrDefault(slider=>slider.Focused);
        if(tab==webcamPage)return new[]{WebcamScale,WebcamHeightScale,WebcamBlur,WebcamMosaic}.FirstOrDefault(slider=>slider.Focused);
        Control? editor=tab==mousePage?MouseEditor:tab==textPage?TextEditor:tab==fpsPage?FpsEditor:null;
        return editor?.Controls.Cast<Control>().Where(row=>row.ContainsFocus).SelectMany(row=>row.Controls.OfType<TrackBar>()).FirstOrDefault(slider=>slider.Focused);
    }
    (bool AudioDuring,int QueueFrames,int QueueMemory,bool WebcamSeparate) SharedPresetOptions()
        =>(settings.AudioCompressionTiming=="During",settings.EncoderQueueFrames,
            settings.EncoderQueueMemoryMB,settings.WebcamSaveMode=="Separate");

    internal void RefreshRecordingPresetOptions()
    {
        var previous=presetOptionBaseline;
        var next=SharedPresetOptions();
        if(AudioDuring.Checked==previous.AudioDuring)
        {
            AudioDuring.Checked=next.AudioDuring;
            AudioAfter.Checked=!next.AudioDuring;
        }
        if(QueueMode.SelectedItem is Choice choice&&choice.Frames==previous.QueueFrames)
            QueueMode.SelectedItem=QueueMode.Items.Cast<Choice>().Single(c=>c.Frames==next.QueueFrames);
        if(MemoryMB.Value==previous.QueueMemory)MemoryMB.Value=next.QueueMemory;
        if(WebcamSeparate.Parent is not null&&WebcamSeparate.Checked==previous.WebcamSeparate)
        {
            WebcamSeparate.Checked=next.WebcamSeparate;
            WebcamOverlay.Checked=!next.WebcamSeparate;
        }
        presetOptionBaseline=next;
        HdrPlusTiming.UpdateShared(settings.Hdr10PlusTiming);
        RefreshSharedWebcamInput();
    }

    internal void RefreshEstimate()
    {
        int frames=((Choice)QueueMode.SelectedItem!).Frames;MemoryMB.Enabled=frames==0;
        var preview=settings.Snapshot();preview.EncoderQueueFrames=frames;preview.EncoderQueueMemoryMB=(int)MemoryMB.Value;
        try{var plan=EncoderQueuePlan.Resolve(preview,settings.Area.Size);Estimate.ForeColor=SystemColors.ControlText;Estimate.Text=L.T("queue.estimate",settings.Area.Width,settings.Area.Height,plan.Frames,((double)plan.Bytes/EncoderQueuePlan.MB).ToString("0.##",System.Globalization.CultureInfo.InvariantCulture));Save.Enabled=true;}
        catch(InvalidOperationException e){Estimate.ForeColor=Color.Firebrick;Estimate.Text=e.Message;Save.Enabled=false;}
        if(ScreenshotFormat.SelectedItem?.ToString()=="JPG"&&!ScreenshotQuality.TryValue(out _))Save.Enabled=false;
        if(!RefreshNamePreviews())Save.Enabled=false;
        try{_ = ToolPaths.Store(ToolsFolder.Text,AppContext.BaseDirectory);}catch(Exception e)when(e is ArgumentException or IOException or NotSupportedException){Save.Enabled=false;}
        if(RecordingBusy||!settingsReady)Save.Enabled=false;
    }
    void RefreshScreenshotOptions()
    {
        bool jpeg=ScreenshotFormat.SelectedItem?.ToString()=="JPG";
        if(ScreenshotQuality.TryValue(out int quality))lastScreenshotQuality=quality;
        else if(!jpeg){ScreenshotQuality.Value=lastScreenshotQuality;}
        ScreenshotQuality.Enabled=ScreenshotSubsampling.Enabled=true;ScreenshotQualitySlider.Enabled=ScreenshotQuality.TryValue(out _);RefreshJpegOptionRows();
        syncingScreenshotQuality=true;try{ScreenshotQualitySlider.Value=lastScreenshotQuality;}finally{syncingScreenshotQuality=false;}
    }
    internal void SaveValues()
    {
        EnsureSettingsReady();
        if(RecordingBusy)return;RefreshEstimate();
        if(!Save.Enabled)return;
        Action? rollbackStartup=null,rollbackTheme=null;string oldTheme=settings.ThemeFile;bool oldButtonDrawing=settings.CustomButtonDrawing,oldThemeTitleBar=settings.ThemeTitleBar;var oldAreaColors=settings.CaptureBorderColors;
        var oldExtra=Settings.AdjustmentFields.ToDictionary(n=>n,n=>typeof(Settings).GetField(n)!.GetValue(settings));string oldClearKey=settings.DrawingClearKey;
        var oldFps=(settings.FpsOverlay,settings.FpsShowSuffix);var oldText=settings.TextOverlay;bool oldTextShow=settings.TextOverlayShowPreview;string oldTextKey=settings.TextPreviewKey;
        var oldJpeg=(settings.ScreenshotJpegli,settings.ScreenshotDct,settings.ScreenshotSmoothing);
        var oldCrop=(settings.AutoCropColorTolerance,settings.AutoCropMinimumPercent);
        int oldWindowFont=settings.WindowMenuFontPoints;
        var oldMouse=settings.MouseEffects;string oldMouseKey=settings.MousePreviewKey;bool oldMouseDisplay=settings.MouseShowEffects;
        var oldWebcam=WebcamOptions.From(settings);
        var oldNames=NameOptions.From(settings);string oldTools=settings.ToolsFolder,oldToolsApproval=settings.ToolsFolderApproval;
        var oldArrows=(settings.AreaArrowInitialDelayMs,settings.AreaArrowRepeatDelayMs,settings.RegionArrowInitialDelayMs,settings.RegionArrowRepeatDelayMs);
        var oldEncodingMode=(settings.ShowWindowsAutomaticEncoding,settings.EncodingMode);
        bool oldExclude=settings.ExcludeMainWindowFromCapture,oldIncludeArea=settings.IncludeAreaWindowInScreenshots;
        bool oldCountdown=settings.UseRecordingCountdown;
        int oldScreenshotMemory=settings.ScreenshotQueueMemoryMB;string oldProcessing=settings.ScreenshotProcessingMode,oldAudioTiming=settings.AudioCompressionTiming;
        string oldHdrPlusTiming=settings.Hdr10PlusTiming;
        int oldSpace=settings.StopFreeSpaceMB,oldFrames=settings.EncoderQueueFrames,oldMemory=settings.EncoderQueueMemoryMB,oldQuality=settings.ScreenshotQuality,oldSampling=settings.ScreenshotSubsampling;string oldFormat=settings.ScreenshotFormat;
        try{
            var draft=ReadEditedShortcuts();
            if(draft.TryGetValue("DrawingClearKey",out var clearKey))ValidateDrawingHistoryKey(clearKey);
            var (shortcuts,conflicts,draftConflicts)=ResolveShortcutDraft(settings,draft);
            ReadJpegOptions();settings.AutoCropColorTolerance=(int)AutoCropTolerance.Value;settings.AutoCropMinimumPercent=(int)AutoCropMinimumPercent.Value;ReadDrawingAndOtherSettings();settings.ThemeFile=SelectedThemeFile;settings.CustomButtonDrawing=ButtonStyleRaised.Checked;settings.ThemeTitleBar=ThemeTitleBar.Checked;settings.CaptureBorderColors=ReadAreaColors();settings.FpsOverlay=FpsEditor.ReadOptions();settings.FpsShowSuffix=FpsSuffix.Checked;settings.TextOverlay=TextEditor.ReadOptions();settings.TextOverlayShowPreview=TextShowPreview.Checked;settings.TextPreviewKey=TextPreviewKey.Value;settings.WindowMenuFontPoints=(int)WindowMenuFontPoints.Value;settings.MouseEffects=MouseEditor.ReadOptions();settings.MousePreviewKey=shortcuts["MousePreviewKey"];settings.DrawingClearKey=shortcuts["DrawingClearKey"];settings.MouseShowEffects=MouseDisplay.Checked;(ReadWebcamOptions() with{Key=shortcuts["WebcamPreviewKey"]}).Apply(settings);settings.ToolsFolder=ToolPaths.Store(ToolsFolder.Text,AppContext.BaseDirectory);if(settings.ToolsFolder!=oldTools)ToolsFolderTrust.Record(settings);settings.AudioCompressionTiming=AudioDuring.Checked?"During":"After";if(HdrPlusTiming.Value!=HdrPlusTiming.Initial)settings.Hdr10PlusTiming=HdrPlusTiming.Value;settings.ScreenshotProcessingMode=ScreenshotSpeed.Checked?"Speed":"Normal";settings.AreaArrowInitialDelayMs=(int)AreaArrowInitialDelay.Value;settings.AreaArrowRepeatDelayMs=(int)AreaArrowRepeatDelay.Value;settings.RegionArrowInitialDelayMs=(int)RegionArrowInitialDelay.Value;settings.RegionArrowRepeatDelayMs=(int)RegionArrowRepeatDelay.Value;ReadNameOptions().Apply(settings);settings.ShowWindowsAutomaticEncoding=ShowWindowsAutomaticEncoding.Checked;if(!settings.ShowWindowsAutomaticEncoding)settings.EncodingMode="Direct";settings.ExcludeMainWindowFromCapture=ExcludeMainWindow.Checked;settings.IncludeAreaWindowInScreenshots=IncludeAreaWindowInScreenshots.Checked;settings.UseRecordingCountdown=UseRecordingCountdown.Checked;settings.StopFreeSpaceMB=(int)StopFreeSpaceMB.Value;settings.EncoderQueueFrames=((Choice)QueueMode.SelectedItem!).Frames;settings.EncoderQueueMemoryMB=(int)MemoryMB.Value;settings.ScreenshotQueueMemoryMB=(int)ScreenshotQueueMemory.Value;settings.ScreenshotFormat=ScreenshotFormat.SelectedItem!.ToString()!;settings.ScreenshotQuality=ScreenshotQuality.Value;settings.ScreenshotSubsampling=ScreenshotSubsampling.SelectedItem?.ToString() switch{"4:2:2"=>422,"4:2:0"=>420,_=>444};rollbackStartup=ApplyStartupPreference();rollbackTheme=ThemeFiles.SaveAreaColors(SelectedThemeFile,settings.CaptureBorderColors);rollbackTheme=null;rollbackStartup=null;if(fileNumberEdited)settings.FileNumbers.SetStart(NextFileNumber.Text);RejectedShortcutConflicts=conflicts;RejectedDraftShortcutConflicts=draftConflicts;DialogResult=DialogResult.OK;Close();}
        catch(Exception e){(settings.ScreenshotJpegli,settings.ScreenshotDct,settings.ScreenshotSmoothing)=oldJpeg;try{rollbackTheme?.Invoke();}catch(Exception rollbackError){System.Diagnostics.Debug.WriteLine(rollbackError);}try{rollbackStartup?.Invoke();}catch(Exception rollbackError){System.Diagnostics.Debug.WriteLine(rollbackError);}foreach(var (n,v) in oldExtra)typeof(Settings).GetField(n)!.SetValue(settings,v);settings.ThemeFile=oldTheme;settings.CustomButtonDrawing=oldButtonDrawing;settings.ThemeTitleBar=oldThemeTitleBar;settings.CaptureBorderColors=oldAreaColors;settings.DrawingClearKey=oldClearKey;(settings.AutoCropColorTolerance,settings.AutoCropMinimumPercent)=oldCrop;(settings.FpsOverlay,settings.FpsShowSuffix)=oldFps;settings.TextOverlay=oldText;settings.TextOverlayShowPreview=oldTextShow;settings.TextPreviewKey=oldTextKey;settings.WindowMenuFontPoints=oldWindowFont;settings.MouseEffects=oldMouse;settings.MousePreviewKey=oldMouseKey;settings.MouseShowEffects=oldMouseDisplay;oldWebcam.Apply(settings);settings.ToolsFolder=oldTools;settings.ToolsFolderApproval=oldToolsApproval;settings.AudioCompressionTiming=oldAudioTiming;settings.Hdr10PlusTiming=oldHdrPlusTiming;settings.ScreenshotProcessingMode=oldProcessing;(settings.AreaArrowInitialDelayMs,settings.AreaArrowRepeatDelayMs,settings.RegionArrowInitialDelayMs,settings.RegionArrowRepeatDelayMs)=oldArrows;oldNames.Apply(settings);(settings.ShowWindowsAutomaticEncoding,settings.EncodingMode)=oldEncodingMode;settings.ExcludeMainWindowFromCapture=oldExclude;settings.IncludeAreaWindowInScreenshots=oldIncludeArea;settings.UseRecordingCountdown=oldCountdown;settings.ScreenshotQueueMemoryMB=oldScreenshotMemory;settings.StopFreeSpaceMB=oldSpace;settings.EncoderQueueFrames=oldFrames;settings.EncoderQueueMemoryMB=oldMemory;settings.ScreenshotQuality=oldQuality;settings.ScreenshotSubsampling=oldSampling;settings.ScreenshotFormat=oldFormat;HelpService.ShowText(this,L.T("ui.105"),e.Message);}
    }
    protected override void Dispose(bool disposing){if(disposing){DisposeWebcamSettings();DisposeSettingsPreparation();Application.RemoveMessageFilter(wheelFilter);help.Dispose();}base.Dispose(disposing);}
}

