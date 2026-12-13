namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    internal readonly Dictionary<string,Button> TabResetButtons=new();
    Settings Defaults()=>new(Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".defaults.ini"));
    Button ResetButton(string id,Action reset)
    {
        var button=new Button{Name="resetTab_"+id,Text=L.T("settings.resetTab"),AutoSize=true};
        button.Click+=(_,_)=>{reset();RefreshEstimate();};TabResetButtons.Add(id,button);return button;
    }
    void AddCornerReset(Control host,Button button,int top=0)
    {
        host.Controls.Add(button);button.BringToFront();
        void Place()=>button.Location=new(Math.Max(0,host.ClientSize.Width-button.Width),top);
        host.ClientSizeChanged+=(_,_)=>Place();
        button.SizeChanged+=(_,_)=>Place();
        Place();
    }
    void InitializeScreenshotResetHeader(FlowLayoutPanel panel)
    {
        var heading=new Label{Text=L.T("screenshot.settings"),AutoSize=true,Font=new Font(Font,FontStyle.Bold)};
        var reset=ResetButton("screenshot",ResetScreenshotTab);
        var row=new Panel{Name="resetTabHeader_screenshot",Margin=new Padding(3,0,3,2)};
        row.Controls.AddRange([heading,reset]);
        bool arranging=false;
        void Arrange()
        {
            if(arranging)return;
            arranging=true;
            try
            {
                reset.Size=reset.PreferredSize;
                row.Size=new Size(Math.Max(heading.Width+reset.Width+8,panel.ClientSize.Width-panel.Padding.Horizontal-SystemInformation.VerticalScrollBarWidth-row.Margin.Horizontal),
                    Math.Max(reset.Height,heading.Height)+2);
                reset.Location=new(row.ClientSize.Width-reset.Width,0);
                heading.Location=new(0,Math.Max(0,(reset.Height-heading.Height)/2));
            }
            finally{arranging=false;}
        }
        panel.ClientSizeChanged+=(_,_)=>Arrange();reset.SizeChanged+=(_,_)=>Arrange();heading.SizeChanged+=(_,_)=>Arrange();
        panel.Controls.Add(row);Arrange();
    }
    void AddTabReset(string id,Control container,Action reset)
    {
        var row=new Panel{Name="resetTabHeader_"+id,Width=Math.Max(1,container.ClientSize.Width-container.Padding.Horizontal-22),Height=36,Margin=new Padding(0,0,0,6)};
        var button=ResetButton(id,reset);button.Anchor=AnchorStyles.Top|AnchorStyles.Right;row.Controls.Add(button);
        void Arrange(){row.Width=Math.Max(button.PreferredSize.Width,container.ClientSize.Width-container.Padding.Horizontal-22);button.Location=new(Math.Max(0,row.ClientSize.Width-button.PreferredSize.Width),0);row.Height=button.PreferredSize.Height+2;}
        row.SizeChanged+=(_,_)=>{button.Left=Math.Max(0,row.ClientSize.Width-button.Width);};container.SizeChanged+=(_,_)=>Arrange();Arrange();container.Controls.Add(row);container.Controls.SetChildIndex(row,0);
    }
    void InitializeTabResets()
    {
        AddTabReset("names",Pages[2],ResetNameTab);
        var textReset=ResetButton("text",()=>{TextEditor.LoadOptions(new());TextShowPreview.Checked=Defaults().TextOverlayShowPreview;WebcamPreviewKey.SetShortcut(Defaults().WebcamPreviewKey);editedShortcutFields.Add("WebcamPreviewKey");TextSharedPreviewKey.SetShortcut(WebcamPreviewKey.Value);});
        AddCornerReset(TextEditor.Parent!,textReset,6);
        AddTabReset("appearance",AppearancePage.Controls[0],()=>{SelectTheme("00_Default.ini");ButtonStyleRaised.Checked=Defaults().CustomButtonDrawing;ThemeTitleBar.Checked=Defaults().ThemeTitleBar;LoadAreaColors(AreaBorderColors.Default);});
        var appearanceHeader=AppearancePage.Controls[0].Controls.Find("resetTabHeader_appearance",false).Single();appearanceHeader.Controls.Add(buttonStyleRow);buttonStyleRow.Location=Point.Empty;appearanceHeader.Height=Math.Max(appearanceHeader.Height,buttonStyleRow.PreferredSize.Height);appearanceHeader.SizeChanged+=(_,_)=>{if(appearanceHeader.Height<buttonStyleRow.PreferredSize.Height)appearanceHeader.Height=buttonStyleRow.PreferredSize.Height;};
        AddTabReset("other",OtherPage.Controls[0],()=>{var d=Defaults();foreach(var (name,number) in AdjustmentEditors)number.Value=Convert.ToDecimal(typeof(Settings).GetField(name)!.GetValue(d));WindowsStartupBox.Checked=false;});
        NumericInputBehavior.Chain(AreaArrowInitialDelay,AreaArrowRepeatDelay);
        NumericInputBehavior.ChainEditors(TextEditor);
        NumericInputBehavior.Chain(AreaColorChannels.Values.SelectMany(x=>x).Cast<Control>().ToArray());NumericInputBehavior.Chain(AdjustmentEditors.Values.Cast<Control>().ToArray());
    }
    internal void ResetRecordingTab()
    {
        var d=Defaults();ShowWindowsAutomaticEncoding.Checked=d.ShowWindowsAutomaticEncoding;ExcludeMainWindow.Checked=d.ExcludeMainWindowFromCapture;IncludeAreaWindowInScreenshots.Checked=d.IncludeAreaWindowInScreenshots;UseRecordingCountdown.Checked=d.UseRecordingCountdown;WindowMenuFontPoints.Value=d.WindowMenuFontPoints;AudioDuring.Checked=d.AudioCompressionTiming=="During";AudioAfter.Checked=!AudioDuring.Checked;
        HdrPlusTiming.Set(d.Hdr10PlusTiming);StopFreeSpaceMB.Value=d.StopFreeSpaceMB;QueueMode.SelectedItem=QueueMode.Items.Cast<Choice>().Single(c=>c.Frames==d.EncoderQueueFrames);MemoryMB.Value=d.EncoderQueueMemoryMB;AreaArrowInitialDelay.Value=d.AreaArrowInitialDelayMs;AreaArrowRepeatDelay.Value=d.AreaArrowRepeatDelayMs;
    }
    internal void ResetScreenshotTab()
    {
        var d=Defaults();ResetJpegOptions(d);ScreenshotFormat.SelectedItem=d.ScreenshotFormat;ScreenshotQuality.Value=d.ScreenshotQuality;ScreenshotSubsampling.SelectedItem=d.ScreenshotSubsampling switch{422=>"4:2:2",420=>"4:2:0",_=>"4:4:4"};ScreenshotQueueMemory.Value=d.ScreenshotQueueMemoryMB;ScreenshotSpeed.Checked=d.ScreenshotProcessingMode=="Speed";ScreenshotNormal.Checked=!ScreenshotSpeed.Checked;AutoCropTolerance.Value=d.AutoCropColorTolerance;AutoCropMinimumPercent.Value=d.AutoCropMinimumPercent;RegionArrowInitialDelay.Value=d.RegionArrowInitialDelayMs;RegionArrowRepeatDelay.Value=d.RegionArrowRepeatDelayMs;RefreshScreenshotOptions();
    }
    internal void ResetNameTab()
    {
        var d=Defaults();RecordingPrefix.Text=d.RecordingPrefix;ScreenshotPrefix.Text=d.ScreenshotPrefix;RecordingDateFormat.SelectedItem=d.RecordingDateFormat;ScreenshotDateFormat.SelectedItem=d.ScreenshotDateFormat;RecordingDigits.Value=d.RecordingNumberDigits;ScreenshotDigits.Value=d.ScreenshotNumberDigits;IncreaseFileNumber.Checked=false;NextFileNumber.Text="1";fileNumberEdited=true;CollisionOnly.Checked=d.SequenceOnCollisionOnly;RecordingSeparator.Text=d.RecordingNumberSeparator;ScreenshotSeparator.Text=d.ScreenshotNumberSeparator;WebcamSuffix.Text=d.WebcamSuffix;foreach(var pair in NameEditors)pair.Value.Load(CaptureFileNames.Default(pair.Key));RefreshEstimate();
    }
}
