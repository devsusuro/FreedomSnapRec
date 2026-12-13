namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly TrackBar qpSlider=CreateVideoSlider(1,51);
    readonly TrackBar qualitySlider=CreateVideoSlider(0,100);
    readonly Label qpValue=new(){Height=22,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
    readonly Label qualityScaleLeft=new(){Text="1",AutoSize=true},qualityScaleRight=new(){Text="51",AutoSize=true};
    bool syncingQuality,videoLosslessRequested;
    Settings? qpQualityPreview;
    string? qualityBeforeQpPreview;
    readonly CheckBox videoLossless=new(){AutoSize=true,AutoCheck=false};
    bool VideoLosslessActive=>videoLosslessRequested&&LosslessOptions.CanUseVideoLossless(SelectedEncoderSettings());

    bool TryMainQuality(out int quality)
    {
        var picker=(QualityPicker)inputs["Quality"];
        return picker.TryValue(qualityBeforeQpPreview??picker.Text,out quality);
    }

    static TrackBar CreateVideoSlider(int min,int max)
        =>new(){Minimum=min,Maximum=max,TickStyle=TickStyle.None,AutoSize=false,Height=27,SmallChange=1,LargeChange=5};
    static Label MakeQualityTitle()=>new(){Text=L.T("ui.028"),Height=32,TextAlign=ContentAlignment.MiddleLeft};
    static void PlaceQualityEditors(Label title,CheckBox lossless,QualityPicker picker,TrackBar quality,TrackBar qp,Label readout,
        Label qualityMin,Label qualityMax,Label qpMin,Label qpMax,int right)
    {
        int titleIndent=TextRenderer.MeasureText("가",title.Font,Size.Empty,TextFormatFlags.NoPadding).Width;
        title.SetBounds(titleIndent,22,118-titleIndent,32);
        lossless.Location=new Point(121,0);
        quality.Location=new Point(lossless.Left,25);
        int sliderWidth=(right-quality.Left-picker.Width-12)/2;
        quality.Width=qp.Width=sliderWidth;
        picker.Location=new Point(quality.Right+6,26);
        qp.Location=new Point(picker.Right+6,25);
        int readoutLeft=qp.Left+4;
        readout.SetBounds(readoutLeft,0,readout.Parent!.ClientSize.Width-readoutLeft-3,22);

        qualityMin.Location=new Point(quality.Left+4,52);
        qualityMax.Location=new Point(quality.Right-qualityMax.PreferredWidth,52);
        qpMin.Location=new Point(qp.Left+4,52);
        qpMax.Location=new Point(qp.Right-qpMax.PreferredWidth,52);
    }

    void InitializeQuality()
    {
        var captureRow=inputs["CaptureApi"].Parent!;
        captureRow.Margin=new Padding(captureRow.Margin.Left,captureRow.Margin.Top,captureRow.Margin.Right,0);
        var row=Row("");
        row.Margin=new Padding(row.Margin.Left,0,row.Margin.Right,row.Margin.Bottom);
        row.MaximumSize=new Size(574,0);row.MinimumSize=new Size(574,0);row.Width=574;
        var content=new Panel{Size=new Size(574,74),Margin=Padding.Empty};
        row.Controls.Add(content);
        var title=MakeQualityTitle();
        var qualityMin=new Label{Text="0",AutoSize=true};
        var qualityMax=new Label{Text="100",AutoSize=true};
        videoLosslessRequested=settings.VideoLossless;
        videoLossless.Text=L.T("quality.lossless");
        videoLossless.MouseEnter+=(_,_)=>recordHint.SetToolTip(videoLossless,L.T("quality.losslessHint"));
        recordHint.SetToolTip(videoLossless,L.T("quality.losslessHint"));
        videoLossless.Click+=(_,_)=>{videoLosslessRequested=!videoLosslessRequested;UpdateEncoderChoice();RefreshPendingSettings();PollEncoderPreflight(immediate:true);};
        var picker=new QualityPicker(settings.Quality,arrowStep:2){Width=56};
        inputs["Quality"]=picker;inputs["QualitySlider"]=qualitySlider;inputs["QpSlider"]=qpSlider;
        qualitySlider.AccessibleName=L.T("ui.028");qpSlider.AccessibleName=L.T("quality.slider");
        content.Controls.AddRange([title,videoLossless,qualitySlider,picker,qpSlider,qualityMin,qualityMax,qualityScaleLeft,qualityScaleRight,qpValue]);
        InitializeQpModeDisplay(content);
        help.Add(content,"qp_mode",L.T("qp.label"),L.T("qp.summary"));
        var qpHelp=content.Controls.OfType<Button>().Single(b=>Equals(b.Tag,"qp_mode"));
        int qpModeRightMargin=qpHelp.Width+9;
        qpHelp.Size=new Size(24,24);
        void LayoutEditors()
        {
            qpModeButton.Location=new Point(content.Width-qpModeButton.Width-qpModeRightMargin,22);
            PlaceQualityEditors(title,videoLossless,picker,qualitySlider,qpSlider,qpValue,qualityMin,qualityMax,
                qualityScaleLeft,qualityScaleRight,qpModeButton.Left-6);
            qpHelp.Location=new Point(picker.Left+(picker.Width-qpHelp.Width)/2,Math.Max(0,(qpValue.Height-qpHelp.Height)/2));
        }
        videoLossless.TextChanged+=(_,_)=>LayoutEditors();
        content.FontChanged+=(_,_)=>LayoutEditors();
        LayoutEditors();
        picker.TextChanged+=(_,_)=>RefreshQualityControls();
        qualitySlider.ValueChanged+=(_,_)=>{if(!syncingQuality&&qualitySlider.Enabled)picker.SetSliderValue(qualitySlider.Value);};
        qpSlider.ValueChanged+=(_,_)=>
        {
            if(syncingQuality||!qpSlider.Enabled)return;
            int qp=qpSlider.Value;
            bool updated=false;
            if(qpSlider.Minimum==0&&(qp==0||!picker.Enabled))
            {
                var config=SelectedEncoderSettings();
                config.QpMode=S("QpMode");
                updated=QpRangeOptions.SelectFixedQp(config,qp);
                if(updated)settings.QpOverrides=config.QpOverrides;
            }
            if(qp>0)picker.SetSliderValue((51-qp)*2);
            if(updated){UpdateEncoderChoice();RefreshPendingSettings();}
        };
    }

    // Both windows use the same display and enablement rules. Their edit transactions are independent.
    static void RefreshQualityEditors(Settings config,bool idle,bool range,bool fixedZeroSelectable,
        QualityPicker picker,TrackBar quality,TrackBar qp,Label qpMin,Label readout,CheckBox lossless)
    {
        bool video=config.CaptureTarget!="Audio",webcam=config.CaptureTarget=="Webcam";
        bool h264=webcam||config.Codec=="H264";
        bool nativeLossless=video&&!webcam&&LosslessOptions.IsLossless(config.Codec);
        bool supportsLossless=LosslessOptions.CanUseVideoLossless(config);
        bool canSelectZero=fixedZeroSelectable&&config.QpMode=="Fixed"&&QpRangeOptions.AllowsFixedZero(config);
        bool fixedZero=canSelectZero&&QpRangeOptions.Get(config).FixedZero;
        bool valid=picker.TryValue(out int qualityValue);
        lossless.Enabled=idle&&supportsLossless;
        lossless.Checked=nativeLossless||supportsLossless&&config.VideoLossless;
        bool qualityEditable=idle&&video&&!lossless.Checked;
        picker.Enabled=qualityEditable&&!fixedZero;
        quality.Enabled=picker.Enabled&&valid;
        if(valid)quality.Value=qualityValue;

        bool windowsQuality=H264SoftwareOptions.UsesWindows(config);
        bool qualityOnly=video&&!webcam&&(windowsQuality||config.EncodingMode=="Automatic"||config.Codec is "AV1" or "MPEG4" or "VP9");
        bool conversion=config.EncodingMode=="Automatic"&&config.KeyframeInterval>0;
        bool applicable=video&&!qualityOnly&&(h264||config.Codec=="HEVC")&&
            (webcam||config.EncodingMode=="Direct"||conversion);
        qp.Minimum=canSelectZero?0:1;
        qpMin.Text=canSelectZero?"0":"1";
        qp.Enabled=qualityEditable&&valid&&applicable&&!(range&&QpRangeOptions.UsesManualBounds(config));
        if(fixedZero)qp.Value=0;
        else if(qp.Enabled)qp.Value=QualityOptions.Qp(qualityValue);

        if(fixedZero)readout.Text=L.T("quality.qpZeroValue");
        else if(!valid||lossless.Checked||!qualityOnly&&!applicable)readout.Text=L.T("quality.qpUnavailable");
        else if(range&&(!qualityOnly||HdrRecordingOptions.Enabled(config)&&QpRangeOptions.Selectable(config)))
        {
            var (min,max)=QpRangeOptions.Bounds(config);
            readout.Text=L.T("quality.qpRange",min,max);
        }
        else if(qualityOnly)readout.Text=L.T("quality.value");
        else readout.Text=L.T("quality.qpValue",QualityOptions.Qp(qualityValue),qp.Minimum,qp.Maximum);
    }

    void RefreshQualityControls()
    {
        if(syncingQuality||changingLanguage||!inputs.TryGetValue("Quality",out var input)||input is not QualityPicker picker||!inputs.ContainsKey("QpMode")||!inputs.ContainsKey("KeyframeInterval"))return;
        qpModeButton.Enabled=!TargetBusy&&!preparingRecording&&inputs["QpMode"].Enabled&&(qpModesSelectable||qpFixedZeroSelectable);
        var config=qpQualityPreview??SelectedEncoderSettings();
        if(qpQualityPreview is null)
        {
            config.KeyframeInterval=((NumericUpDown)inputs["KeyframeInterval"]).Value;
            config.QpMode=S("QpMode");
            if(picker.TryValue(out int quality))config.Quality=quality;
        }
        bool range=config.QpMode=="Range"&&(qpModesSelectable||config.CaptureTarget=="Webcam");
        syncingQuality=true;
        try
        {
            if(qpQualityPreview is not null)picker.SetSliderValue(config.Quality);
            RefreshQualityEditors(config,!TargetBusy,range,qpFixedZeroSelectable,picker,qualitySlider,qpSlider,qualityScaleLeft,qpValue,videoLossless);
        }
        finally{syncingQuality=false;}
    }

    void MoveHardwareOption()
    {
        var hardware=inputs["Hardware"].Parent!;
        panel.Controls.SetChildIndex(hardware,panel.Controls.GetChildIndex(automatic.Parent!)+1);
        AlignRecordingFormatRows();
        InitializeAudioModeNotice();
    }
}
