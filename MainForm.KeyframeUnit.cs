namespace FreedomSnapRec;
public sealed partial class MainForm
{
    bool changingKeyframeUnit,keyframePolicyReady,normalizingCpuHevc;
    int previousKeyframeUnit;
    internal Action<string>? KeyframeAdjustmentNotice;
    void InitializeKeyframeUnitButtons(ComboBox value)
    {
        value.Visible=false;value.TabStop=false;
        var choices=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty};
        foreach(var (index,key) in new[]{(0,"keyframe.seconds"),(1,"keyframe.frames")})
        {
            var button=new RadioButton{Text=L.T(key),Appearance=Appearance.Button,TextAlign=ContentAlignment.MiddleCenter,Checked=value.SelectedIndex==index,Margin=new Padding(2,0,2,0)};
            TrimKeyframeButton(button);
            button.CheckedChanged+=(s,e)=>{if(button.Checked&&value.SelectedIndex!=index)value.SelectedIndex=index;};
            value.SelectedIndexChanged+=(s,e)=>button.Checked=value.SelectedIndex==index;
            value.EnabledChanged+=(s,e)=>button.Enabled=value.Enabled;choices.Controls.Add(button);
        }
        value.Parent!.Controls.Add(choices);
        previousKeyframeUnit=value.SelectedIndex;
        SetKeyframeNumberFormat(value.SelectedIndex==0);
        if(value.SelectedIndex==1){var number=(NumericUpDown)inputs["KeyframeInterval"];number.Value=Math.Round(number.Value,0,MidpointRounding.AwayFromZero);}
        value.SelectedIndexChanged+=(s,e)=>ConvertKeyframeUnit(value);
    }
    void SetKeyframeNumberFormat(bool seconds)
    {
        var number=(NumericUpDown)inputs["KeyframeInterval"];number.DecimalPlaces=seconds?3:0;number.Increment=seconds?settings.KeyframeSmallSecondsStep:settings.KeyframeSmallFramesStep;
    }
    void ConvertKeyframeUnit(ComboBox value)
    {
        if(changingLanguage||changingKeyframeUnit||value.SelectedIndex<0||previousKeyframeUnit==value.SelectedIndex)return;
        var number=(NumericUpDown)inputs["KeyframeInterval"];bool limited;
        decimal converted=KeyframeOptions.ConvertUnit(number.Value,((NumericUpDown)inputs["Fps"]).Value,value.SelectedIndex==1,number.Maximum,out limited);
        changingKeyframeUnit=true;
        try{previousKeyframeUnit=value.SelectedIndex;SetKeyframeNumberFormat(value.SelectedIndex==0);number.Value=converted;}
        finally{changingKeyframeUnit=false;}
        if(limited)SetStatus(L.T("keyframe.conversionLimited",converted),showDialog:false);
        UpdateEncoderChoice();RefreshPendingSettings();
    }
    void ArrangeKeyframeRow()
    {
        var old=inputs["KeyframeInterval"].Parent!;int index=panel.Controls.GetChildIndex(old);
        var label=old.Controls.OfType<Label>().Single();
        var number=(NumericUpDown)inputs["KeyframeInterval"];AttachSmallAdjustmentHint(number);number.Width=Math.Max(number.Width/2,TextRenderer.MeasureText("0.000",number.Font,Size.Empty,TextFormatFlags.NoPadding).Width+SystemInformation.VerticalScrollBarWidth+8);
        var reset=new Button{Name="keyframeReset",Text=L.T("keyframe.reset"),Margin=new Padding(2,0,2,0)};TrimKeyframeButton(reset);reset.Click+=(_,_)=>number.Value=0;reset.Enabled=number.Enabled;number.EnabledChanged+=(_,_)=>reset.Enabled=number.Enabled;
        var helpButton=old.Controls.OfType<Button>().Single();old.Controls.Add(reset);old.Controls.SetChildIndex(reset,old.Controls.GetChildIndex(helpButton));
        var table=new TableLayoutPanel{Width=570,MinimumSize=new Size(570,0),MaximumSize=new Size(570,0),ColumnCount=2,RowCount=1,AutoSize=true,Margin=old.Margin};
        int labelWidth=TextRenderer.MeasureText(label.Text,Font,Size.Empty,TextFormatFlags.SingleLine).Width+8;
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,labelWidth));table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        label.TextChanged+=(_,_)=>table.ColumnStyles[0].Width=TextRenderer.MeasureText(label.Text,Font,Size.Empty,TextFormatFlags.SingleLine).Width+8;
        var right=new TableLayoutPanel{AutoSize=true,ColumnCount=2,RowCount=1,Margin=Padding.Empty,Dock=DockStyle.Fill};right.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var buttons=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=new Padding(0,0,8,0),Anchor=AnchorStyles.Right};
        foreach(Control control in old.Controls.Cast<Control>().Where(c=>c!=label&&c!=number).ToArray())buttons.Controls.Add(control);
        var unit=(ComboBox)inputs["KeyframeUnit"];var steps=NumericSteps("keyframeStep",number,()=>unit.SelectedIndex==0?settings.KeyframeLargeSecondsStep:settings.KeyframeLargeFramesStep);steps.Margin=new Padding(0,3,0,0);buttons.Controls.Add(steps);buttons.Controls.SetChildIndex(steps,0);
        reset.Margin=new Padding(2,2,2,0);foreach(var choice in buttons.Controls.OfType<FlowLayoutPanel>())if(choice!=steps)choice.Margin=new Padding(0,2,0,0);
        right.Controls.Add(number,0,0);right.Controls.Add(buttons,1,0);
        label.Dock=DockStyle.Fill;label.Margin=Padding.Empty;label.MinimumSize=new Size(0,32);label.TextAlign=ContentAlignment.MiddleLeft;
        table.Controls.Add(label,0,0);table.Controls.Add(right,1,0);
        panel.Controls.Remove(old);panel.Controls.Add(table);panel.Controls.SetChildIndex(table,index);old.Dispose();
    }
    static void TrimKeyframeButton(Control button)
    {
        void Fit(){button.AutoSize=false;button.Padding=Padding.Empty;button.Size=new Size(TextRenderer.MeasureText(button.Text,button.Font,Size.Empty,TextFormatFlags.SingleLine).Width+16,Math.Max(30,button.Font.Height+10));}
        Fit();button.TextChanged+=(_,_)=>Fit();button.FontChanged+=(_,_)=>Fit();
    }
    void InitializeKeyframePolicy()
    {
        keyframePolicyReady=true;
        ((CheckBox)inputs["FixedFps"]).CheckedChanged+=(s,e)=>UpdateEncoderChoice();
        Shown+=(s,e)=>NormalizeCpuHevcKeyframes();
    }
    void NormalizeCpuHevcKeyframes()
    {
        if(!keyframePolicyReady||changingLanguage||changingKeyframeUnit||normalizingCpuHevc||TargetBusy||!direct.Checked||settings.CaptureTarget is "Audio" or "Webcam"||S("Codec")!="HEVC"||B("FixedFps")||S("Container")=="avi")return;
        if(((EncoderChoice)((ComboBox)inputs["DirectEncoder"]).SelectedItem!).Id!="CPU"||SelectedH265Software!="Kvazaar")return;
        var unit=(ComboBox)inputs["KeyframeUnit"];if(unit.SelectedIndex!=0||((NumericUpDown)inputs["KeyframeInterval"]).Value<=0)return;
        normalizingCpuHevc=true;
        try
        {
            unit.SelectedIndex=1;string notice=L.T("keyframe.hevcAutoFrames");SetStatus(notice,showDialog:false);
            if(KeyframeAdjustmentNotice is not null)KeyframeAdjustmentNotice(notice);
            else if(!preview&&IsHandleCreated)
            {
                bool previous=editingEncoderSettings;editingEncoderSettings=true;
                try{HelpService.ShowText(this,L.T("keyframe.adjustmentTitle"),notice);}
                finally{editingEncoderSettings=previous;}
            }
        }
        finally{normalizingCpuHevc=false;}
    }
}
