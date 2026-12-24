namespace FreedomSnapRec;
public sealed partial class MainForm
{
    internal static bool SupportsContainer(string codec,string container)=>ContainerCodecPolicy.Supports(codec,container);
    bool aviFixedFpsForced,updatingAviFixedFps;
    void RefreshAviFixedFps()
    {
        if(updatingAviFixedFps||!inputs.TryGetValue("FixedFps",out var control))return;
        var check=(CheckBox)control;bool avi=S("Container")=="avi";
        updatingAviFixedFps=true;
        try
        {
            if(avi&&!aviFixedFpsForced){settings.FixedFpsBeforeAvi=check.Checked;aviFixedFpsForced=true;}
            if(!avi&&aviFixedFpsForced){aviFixedFpsForced=false;check.Checked=settings.FixedFpsBeforeAvi;}
            if(avi)check.Checked=true;else settings.FixedFpsBeforeAvi=check.Checked;
            check.Enabled=!NoRecording&&!avi&&session?.Active!=true&&session?.Finalizing!=true&&settings.CaptureTarget!="Webcam";
        }
        finally{updatingAviFixedFps=false;}
    }
    void NormalizeContainer()
    {
        if(changingLanguage||!inputs.ContainsKey("Container")||!inputs.TryGetValue("Codec",out var control))return;
        string codec=ContainerCodecPolicy.Select(S("Codec"),S("Container"));
        if(S("Codec")!=codec)((ComboBox)control).SelectedItem=codec;
        control.Invalidate();
    }

    void OnVideoCodecChanged()
    {
        if(changingLanguage)return;
        var codec=(ComboBox)inputs["Codec"];
        if(codec.SelectedItem is string selected&&!SupportsContainer(selected,S("Container")))
        {
            // The container change handler refreshes the codec, audio and FPS controls.
            ((ComboBox)inputs["Container"]).SelectedItem="mkv";
            return;
        }
        UpdateEncoderChoice();
    }
    void InitializeContainer()
    {
        // The existing value model preserves INI and validation behavior; radios are the visible editor.
        Combo("Container",L.T("ui.020"),ContainerCodecPolicy.Formats,settings.Container);
        var value=(ComboBox)inputs["Container"];value.Visible=false;value.TabStop=false;
        var row=value.Parent!;
        foreach(var id in ContainerCodecPolicy.Formats)
        {
            var choice=new ContainerFormatButton{Text=id.ToUpperInvariant(),Appearance=Appearance.Button,TextAlign=ContentAlignment.MiddleCenter,AutoSize=false,Size=new Size(56,30),Margin=new Padding(1,3,2,3),Tag=id,Checked=value.Text==id};
            choice.CheckedChanged+=(s,e)=>{if(choice.Checked&&value.Text!=id)value.SelectedItem=id;};
            value.SelectedIndexChanged+=(s,e)=>choice.Checked=value.Text==id;
            value.EnabledChanged+=(s,e)=>RefreshContainerButtons();
            row.Controls.Add(choice);
        }
    }
    void RefreshContainerButtons()
    {
        var value=(ComboBox)inputs["Container"];
        foreach(var choice in value.Parent!.Controls.OfType<RadioButton>())choice.Enabled=value.Enabled;
    }
    void RefreshRecordingOutputControls()
    {
        bool editable=!TargetBusy;
        inputs["Container"].Enabled=inputs["AudioCodec"].Enabled=editable&&settings.CaptureTarget!="Audio";
        inputs["OutputFolder"].Enabled=browseOutputButton.Enabled=editable;
        inputs["SampleRate"].Enabled=inputs["Bitrate"].Enabled=inputs["Channels"].Enabled=editable;
        RefreshMoovAvailability();
    }
    RadioButton? fixedFpsChoice,variableFpsChoice;
    void RefreshFpsChoiceText()
    {
        if(fixedFpsChoice is null||variableFpsChoice is null)return;
        fixedFpsChoice.Text=L.T("fps.fixed");variableFpsChoice.Text=L.T("fps.variable");
    }
    void RefreshFpsChoiceState()
    {
        if(fixedFpsChoice is null||variableFpsChoice is null)return;
        var value=(CheckBox)inputs["FixedFps"];
        (value.Checked?fixedFpsChoice:variableFpsChoice).Checked=true;
        fixedFpsChoice.Enabled=variableFpsChoice.Enabled=value.Enabled;
    }
    void ArrangeFpsOptions()
    {
        var old=inputs["Fps"].Parent!;var fixedRow=inputs["FixedFps"].Parent!;
        var table=new TableLayoutPanel{Width=570,MinimumSize=new Size(570,0),MaximumSize=new Size(570,0),AutoSize=true,ColumnCount=5,RowCount=1,Margin=old.Margin};
        foreach(int width in new[]{140,86,40})table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,width));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,194));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var label=old.Controls.OfType<Label>().Single();var helpButton=old.Controls.OfType<Button>().Single();var number=(NumericUpDown)inputs["Fps"];number.Width=80;AttachSmallAdjustmentHint(number);
        table.Controls.Add(label,0,0);table.Controls.Add(number,1,0);var steps=NumericSteps("fpsStep",number,()=>settings.FpsLargeStep);steps.Margin=new Padding(0,3,0,0);table.Controls.Add(steps,2,0);
        var fixedFps=(CheckBox)inputs["FixedFps"];
        var choices=new FlowLayoutPanel{AutoSize=false,Size=new Size(194,36),Margin=Padding.Empty,WrapContents=false};
        choices.Controls.Add(fixedFps);fixedFps.Visible=false;fixedFps.TabStop=false;
        fixedFpsChoice=CreateFpsChoice(true);
        variableFpsChoice=CreateFpsChoice(false);
        choices.Controls.AddRange([fixedFpsChoice,variableFpsChoice]);
        fixedFps.CheckedChanged+=(_,_)=>RefreshFpsChoiceState();
        fixedFps.EnabledChanged+=(_,_)=>RefreshFpsChoiceState();
        table.Controls.Add(choices,3,0);table.Controls.Add(helpButton,4,0);
        RefreshFpsChoiceText();RefreshFpsChoiceState();

        RadioButton CreateFpsChoice(bool fixedRate)
        {
            var button=new RadioButton{Appearance=Appearance.Button,TextAlign=ContentAlignment.MiddleCenter,Size=new Size(92,30),Margin=new Padding(1,3,2,3)};
            button.CheckedChanged+=(_,_)=>{if(button.Checked)fixedFps.Checked=fixedRate;};
            return button;
        }
        panel.Controls.Remove(old);panel.Controls.Remove(fixedRow);old.Dispose();fixedRow.Dispose();panel.Controls.Add(table);Control keyframeRow=inputs["KeyframeInterval"];while(keyframeRow.Parent!=panel)keyframeRow=keyframeRow.Parent!;panel.Controls.SetChildIndex(table,panel.Controls.GetChildIndex(keyframeRow));
    }
}
