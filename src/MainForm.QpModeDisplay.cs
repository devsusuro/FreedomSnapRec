namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly Button qpModeButton=new(){Height=48,Width=80,Margin=new Padding(3,1,3,1)};
    bool qpModesSelectable,qpFixedZeroSelectable;

    void InitializeQpModeDisplay(Control row)
    {
        var value=new AppComboBox{Visible=false,TabStop=false,DropDownStyle=ComboBoxStyle.DropDownList};
        var choices=new[]{new LocalizedChoice("Fixed"),new LocalizedChoice("Range")};
        value.Items.AddRange(choices);
        value.SelectedItem=settings.QpMode=="Range"?choices[1]:choices[0];
        inputs["QpMode"]=value;
        row.Controls.Add(value);
        value.SelectedIndexChanged+=(_,_)=>RefreshQualityControls();
        qpModeButton.Text=L.T("qp.openControl");
        qpModeButton.Click+=(_,_)=>Try(OpenQpModeDialog);
        row.Controls.Add(qpModeButton);
        AmdQpRange.SupportChanged+=AmdRangeSupportChanged;
        Disposed+=(_,_)=>AmdQpRange.SupportChanged-=AmdRangeSupportChanged;
    }

    void OpenQpModeDialog()=>OpenQpModeAt(null);

    void OpenQpModeAt(string? searchTitle)
    {
        var value=(ComboBox)inputs["QpMode"];
        if(!value.Enabled||!qpModeButton.Enabled||TargetBusy||preparingRecording)return;
        var mainQualityPicker=(QualityPicker)inputs["Quality"];
        string originalQualityText=mainQualityPicker.Text;
        int originalQpPosition=qpSlider.Value;
        var config=SelectedEncoderSettings();
        config.KeyframeInterval=((NumericUpDown)inputs["KeyframeInterval"]).Value;
        config.QpMode=S("QpMode");
        if(mainQualityPicker.TryValue(out var quality))config.Quality=quality;
        var saved=QpRangeOptions.Get(config);
        var automaticBounds=QpRangeOptions.AutomaticBounds(config);
        var (floor,ceiling)=QpRangeOptions.LegalBounds(config);
        bool savedRange=saved.Manual&&QpRangeOptions.Valid(config,saved.Min,saved.Max);

        using var dialog=new QpModeDialog
        {
            Text=L.T("qp.label"),StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
            ClientSize=new Size(598,332),MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,Font=Font
        };
        var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(12)};
        var qualityPanel=new Panel{Size=new Size(568,74),Margin=new Padding(3,0,3,3)};
        var qualityTitle=MakeQualityTitle();
        var lossless=new CheckBox{Text=L.T("quality.lossless"),AutoSize=true,Checked=config.VideoLossless};
        var qualityPicker=new QualityPicker(config.Quality,arrowStep:2){Width=56};
        var qualityTrack=CreateVideoSlider(0,100);
        var qpTrack=CreateVideoSlider(1,51);
        qualityTrack.AccessibleName=L.T("ui.028");qpTrack.AccessibleName=L.T("quality.slider");
        qpTrack.Name="qpSearchSlider";
        var qualityReadout=new Label{TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        var qualityMin=new Label{Text="0",AutoSize=true};var qualityMax=new Label{Text="100",AutoSize=true};
        var qpMin=new Label{Text="1",AutoSize=true};var qpMax=new Label{Text="51",AutoSize=true};
        qualityPanel.Controls.AddRange([qualityTitle,lossless,qualityTrack,qualityPicker,qpTrack,qualityReadout,qualityMin,qualityMax,qpMin,qpMax]);
        recordHint.SetToolTip(lossless,L.T("quality.losslessHint"));
        var modeTitle=new Label{Text=L.T("qp.modeHeading"),AutoSize=true};
        var options=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
        var fixedMode=new RadioButton{Text=L.ChoiceText("Fixed"),Appearance=Appearance.Button,TextAlign=ContentAlignment.MiddleCenter,Size=new(145,33)};
        var rangeMode=new RadioButton{Text=L.ChoiceText("Range"),Appearance=Appearance.Button,TextAlign=ContentAlignment.MiddleCenter,Size=new(145,33)};
        options.Controls.AddRange([fixedMode,rangeMode]);
        help.Add(options,"qp_control_mode",L.T("qp.label"),"qp_control_mode.md");

        var manual=new CheckBox{Text=L.T("qp.manualBounds"),AutoSize=true,Checked=savedRange};
        var minimum=new NumericUpDown{Minimum=floor,Maximum=ceiling,Width=72,Value=savedRange?saved.Min:automaticBounds.Min};
        var maximum=new NumericUpDown{Minimum=Math.Max(1,floor),Maximum=ceiling,Width=72,Value=savedRange?saved.Max:automaticBounds.Max};
        var bounds=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
        void AddBound(string label,NumericUpDown box)
        {
            bounds.Controls.Add(new Label{Text=L.T(label),AutoSize=true,Margin=new Padding(4,7,4,0)});
            bounds.Controls.Add(box);
        }
        AddBound("qp.minimum",minimum);
        AddBound("qp.maximum",maximum);
        NumericInputBehavior.Chain(true,minimum,maximum);
        var error=new Label{AutoSize=true,MaximumSize=new Size(550,0),ForeColor=Color.Firebrick};
        var ok=new Button{Text=L.T("qp.confirmEnter"),Size=new Size(100,32)};
        var cancel=new Button{Text=L.T("settings.cancel"),Size=new Size(90,32),DialogResult=DialogResult.Cancel};
        cancel.Margin=new Padding(cancel.Width-ok.Margin.Right,cancel.Margin.Top,cancel.Margin.Right,cancel.Margin.Bottom);
        var footer=new TableLayoutPanel{Dock=DockStyle.Bottom,Height=50,ColumnCount=1,RowCount=1};
        var actions=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Anchor=AnchorStyles.None};
        actions.Controls.AddRange([ok,cancel]);footer.Controls.Add(actions,0,0);
        int modeButtonsWidth=fixedMode.Width+fixedMode.Margin.Right+rangeMode.Margin.Left+rangeMode.Width;
        int shift=(dialog.ClientSize.Width-modeButtonsWidth)/2-body.Padding.Left-options.Margin.Left-fixedMode.Margin.Left;
        var headingRow=new Panel{Width=dialog.ClientSize.Width-body.Padding.Horizontal-6,Margin=new Padding(3,0,3,0)};
        var zeroHelpText=new Label{Text=L.T("qp.zeroHelp"),AutoSize=true};
        headingRow.Controls.AddRange([modeTitle,zeroHelpText]);
        help.Add(headingRow,"qp_zero",zeroHelpText.Text,L.T("qp.zeroHelpSummary"));
        var zeroHelp=headingRow.Controls.OfType<Button>().Single();
        Control[] modeControls=[options,manual,bounds,error];
        foreach(var control in modeControls)
        {
            var margin=control.Margin;
            margin.Left+=shift;
            control.Margin=margin;
        }
        error.MaximumSize=new Size(dialog.ClientSize.Width-body.Padding.Horizontal-error.Margin.Horizontal,0);
        body.Controls.Add(qualityPanel);
        body.Controls.Add(headingRow);
        body.Controls.AddRange(modeControls);
        dialog.Controls.Add(body);dialog.Controls.Add(footer);
        headingRow.Height=Math.Max(zeroHelp.Height,Math.Max(modeTitle.PreferredHeight,zeroHelpText.PreferredHeight)+6);
        zeroHelp.Location=new Point(headingRow.Width-zeroHelp.Width,(headingRow.Height-zeroHelp.Height)/2);
        zeroHelpText.Location=new Point(zeroHelp.Left-zeroHelpText.PreferredWidth-6,(headingRow.Height-zeroHelpText.PreferredHeight)/2);
        modeTitle.Location=new Point(shift+3,(headingRow.Height-modeTitle.PreferredHeight)/2);
        PlaceQualityEditors(qualityTitle,lossless,qualityPicker,qualityTrack,qpTrack,qualityReadout,qualityMin,qualityMax,qpMin,qpMax,540);
        int readoutRight=qualityReadout.Right;
        qualityReadout.Left=qualityPicker.Right;
        qualityReadout.Width=readoutRight-qualityReadout.Left;
        dialog.AcceptButton=ok;dialog.CancelButton=cancel;

        rangeMode.Checked=qpModesSelectable&&config.QpMode=="Range";
        fixedMode.Checked=!rangeMode.Checked;
        (int Min,int Max) draftBounds=(savedRange?saved.Min:automaticBounds.Min,savedRange?saved.Max:automaticBounds.Max);
        bool syncing=false;
        void RefreshState()
        {
            if(syncing)return;
            syncing=true;
            try
            {
                if(qualityPicker.TryValue(out int currentQuality))config.Quality=currentQuality;
                config.QpMode=rangeMode.Checked?"Range":"Fixed";
                bool losslessActive=LosslessOptions.UsesVideoLossless(config);
                rangeMode.Enabled=value.Enabled&&qpModesSelectable&&!losslessActive;
                fixedMode.Enabled=value.Enabled&&!losslessActive;
                manual.Enabled=rangeMode.Enabled&&rangeMode.Checked;
                minimum.Enabled=maximum.Enabled=manual.Enabled&&manual.Checked;
                ok.Enabled=value.Enabled;
                if(!manual.Checked)
                {
                    automaticBounds=QpRangeOptions.AutomaticBounds(config);
                    minimum.Value=automaticBounds.Min;
                    maximum.Value=automaticBounds.Max;
                }
                var next=QpRangeOptions.Get(config) with{Manual=manual.Checked,Min=(int)minimum.Value,Max=(int)maximum.Value};
                QpRangeOptions.Set(config,next);
                RefreshQualityEditors(config,value.Enabled,rangeMode.Checked,qpFixedZeroSelectable,
                    qualityPicker,qualityTrack,qpTrack,qpMin,qualityReadout,lossless);
                if(manual.Checked&&rangeMode.Checked)qpTrack.Enabled=false;
                RefreshQualityControls();
            }
            finally{syncing=false;}
        }
        manual.CheckedChanged+=(_,_)=>
        {
            if(syncing)return;
            if(!manual.Checked)draftBounds=((int)minimum.Value,(int)maximum.Value);
            var shown=manual.Checked?draftBounds:automaticBounds;
            minimum.Value=shown.Min;maximum.Value=shown.Max;
            RefreshState();
        };
        fixedMode.CheckedChanged+=(_,_)=>RefreshState();
        rangeMode.CheckedChanged+=(_,_)=>RefreshState();
        minimum.ValueChanged+=(_,_)=>RefreshState();
        maximum.ValueChanged+=(_,_)=>RefreshState();
        qualityPicker.TextChanged+=(_,_)=>RefreshState();
        lossless.CheckedChanged+=(_,_)=>
        {
            if(syncing)return;
            config.VideoLossless=lossless.Checked;
            RefreshState();
        };
        qualityTrack.ValueChanged+=(_,_)=>{if(!syncing&&qualityTrack.Enabled)qualityPicker.SetSliderValue(qualityTrack.Value);};
        qpTrack.ValueChanged+=(_,_)=>
        {
            if(syncing||!qpTrack.Enabled)return;
            int qp=qpTrack.Value;
            bool updated=qpFixedZeroSelectable&&QpRangeOptions.SelectFixedQp(config,qp);
            if(qp>0)qualityPicker.SetSliderValue((51-qp)*2);
            if(updated)RefreshState();
        };
        void Confirm()
        {
            if(!value.Enabled||rangeMode.Checked&&!qpModesSelectable)return;
            if(qualityPicker.Enabled&&!qualityPicker.TryValue(out _))
            {
                error.Text=L.T("quality.invalid");qualityPicker.Focus();return;
            }
            var next=saved;
            if(rangeMode.Checked)
            {
                int min=(int)minimum.Value,max=(int)maximum.Value;
                if(manual.Checked&&!QpRangeOptions.Valid(config,min,max))
                {
                    error.Text=L.T("qp.invalidBounds",floor,ceiling);
                    maximum.Focus();
                    return;
                }
                next=next with{Manual=manual.Checked,Min=min,Max=max};
            }
            if(fixedMode.Checked&&qpFixedZeroSelectable)next=next with{FixedZero=QpRangeOptions.Get(config).FixedZero};
            QpRangeOptions.Set(config,next);
            dialog.DialogResult=DialogResult.OK;
        }
        dialog.Confirm=Confirm;
        ok.Click+=(_,_)=>Confirm();
        void Changed(object? sender,EventArgs args)=>RefreshState();
        bool accepted=false;
        try
        {
            // Recording and settings reads use the original quality until the dialog is confirmed.
            qualityBeforeQpPreview=originalQualityText;
            qpQualityPreview=config;
            RefreshState();
            value.EnabledChanged+=Changed;
            accepted=ShowAdvancedEncodingDialog(dialog,searchTitle)==DialogResult.OK;
        }
        finally
        {
            value.EnabledChanged-=Changed;
            qpQualityPreview=null;
            qualityBeforeQpPreview=null;
            if(!accepted&&!IsDisposed)
            {
                if(mainQualityPicker.Text!=originalQualityText)mainQualityPicker.Text=originalQualityText;
                RefreshQualityControls();
                if(!qpSlider.Enabled)qpSlider.Value=Math.Clamp(originalQpPosition,qpSlider.Minimum,qpSlider.Maximum);
                RefreshPendingSettings();
            }
        }
        if(!accepted||IsDisposed)return;
        settings.QpOverrides=config.QpOverrides;
        videoLosslessRequested=config.VideoLossless;
        mainQualityPicker.SetSliderValue(config.Quality);
        value.SelectedIndex=rangeMode.Checked?1:0;
        UpdateEncoderChoice();
        RefreshPendingSettings();
        PollEncoderPreflight(immediate:true);
    }

    internal static bool IsQpModeDialog(Form form)=>form is QpModeDialog;
    sealed class QpModeDialog:Form
    {
        internal Action? Confirm;
        protected override bool ProcessCmdKey(ref Message message,Keys keyData)
        {
            if(keyData is not (Keys.Space or Keys.Enter))return base.ProcessCmdKey(ref message,keyData);
            Confirm?.Invoke();
            return true;
        }
    }

    void AmdRangeSupportChanged()
    {
        if(IsDisposed||!IsHandleCreated)return;
        try{BeginInvoke(new Action(()=>{if(!IsDisposed)UpdateEncoderChoice();}));}catch(InvalidOperationException){}
    }
    bool OpenH264QpSelectable=>settings.CaptureTarget!="Audio"&&S("Codec")=="H264"&&!WindowsH264Selected&&automatic.Checked&&((NumericUpDown)inputs["KeyframeInterval"]).Value>0;
    void RefreshQpModeDisplay(bool idle)
    {
        var value=(ComboBox)inputs["QpMode"];
        var config=SelectedEncoderSettings();
        config.VideoLossless=false;
        qpModesSelectable=OpenH264QpSelectable||CurrentDirectEncoder.Available&&QpRangeOptions.Selectable(config);
        qpFixedZeroSelectable=CurrentDirectEncoder.Available&&QpRangeOptions.AllowsFixedZero(config);
        value.Enabled=idle&&!preparingRecording&&(qpModesSelectable||qpFixedZeroSelectable);
        qpModeButton.Enabled=value.Enabled;
        qpModeButton.Text=L.T("qp.openControl");
    }
} 
