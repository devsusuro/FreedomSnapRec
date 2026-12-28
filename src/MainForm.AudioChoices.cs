namespace FreedomSnapRec;
public sealed partial class MainForm
{
    bool normalizingAudio;
    (string Chosen,string Lowered)? loweredBitrate;
    Label pcmDepth=null!;
    FlowLayoutPanel audioFormatRow=null!;
    void ApplyContainerAudioDefault()
    {
        if(changingLanguage||settings.CaptureTarget=="Audio"||!inputs.TryGetValue("AudioCodec",out var control))return;
        if(S("Container") is "mp4" or "mkv")((ComboBox)control).SelectedItem="AAC";
    }
    void InitializeAudioChoices()
    {
        pcmDepth=new Label{Text="16 bit",AutoSize=false,Width=60,Height=32,Margin=new Padding(3,3,3,0),TextAlign=ContentAlignment.MiddleLeft};
        inputs["Bitrate"].Parent!.Controls.Add(pcmDepth);
        var bitrate=(ComboBox)inputs["Bitrate"];
        // A manual change supersedes the remembered rate even if the user later returns to 192.
        bitrate.SelectedIndexChanged+=(_,_)=>
        {
            if(!normalizingAudio&&!changingLanguage&&bitrate.SelectedItem is string&&S("AudioCodec")=="Opus")
                loweredBitrate=null;
        };
        foreach(string key in new[]{"AudioCodec","SampleRate","Bitrate","Channels"})((ComboBox)inputs[key]).SelectedIndexChanged+=(_,_)=>NormalizeAudioChoices();
        InitializeAudioChoiceButtons("AudioCodec");
        var channels=(AppComboBox)inputs["Channels"];
        channels.Margin=new Padding(3,3,3,0);
        void FitChannels()
        {
            int textWidth=AudioChannelLayout.Choices.Max(choice=>TextRenderer.MeasureText(L.ChoiceText(choice),channels.Font).Width);
            channels.Width=Math.Max(125,textWidth+28);
        }
        channels.FontChanged+=(_,_)=>FitChannels();
        channels.Parent!.Controls.OfType<Label>().First().TextChanged+=(_,_)=>FitChannels();
        FitChannels();
        ArrangeAudioFormatRow();
        NormalizeAudioChoices();
    }
    void ArrangeAudioFormatRow()
    {
        var bitrate=(ComboBox)inputs["Bitrate"];bitrate.Width=60;
        const int minimumRateWidth=72;
        var rate=(ComboBox)inputs["SampleRate"];rate.Width=minimumRateWidth;
        int index=panel.Controls.GetChildIndex(bitrate.Parent!);
        audioFormatRow=Row("");
        audioFormatRow.Name="audioFormatRow";
        audioFormatRow.WrapContents=false;
        panel.Controls.SetChildIndex(audioFormatRow,index);
        foreach(string key in new[]{"SampleRate","Bitrate","Channels"})
        {
            var group=(FlowLayoutPanel)inputs[key].Parent!;
            group.WrapContents=false;
            group.MinimumSize=group.MaximumSize=Size.Empty;
            group.AutoSizeMode=AutoSizeMode.GrowAndShrink;
            group.Margin=new Padding(0,0,key=="Channels"?0:6,0);
            var label=group.Controls.OfType<Label>().First();
            label.Margin=new Padding(0,3,0,0);
            // Shift the centered text up 4 px while keeping the dropdown row in place.
            label.Padding=new Padding(0,0,0,8);
            void FitLabel()
            {
                int width=TextRenderer.MeasureText(label.Text,label.Font).Width;
                if(key=="Bitrate")
                    width=Math.Max(TextRenderer.MeasureText(L.T("ui.044"),label.Font).Width,
                        TextRenderer.MeasureText(L.T("audio.pcmDepth"),label.Font).Width);
                label.Width=width;
            }
            label.TextChanged+=(_,_)=>FitLabel();
            label.FontChanged+=(_,_)=>FitLabel();
            group.TabIndex=audioFormatRow.Controls.Count;
            audioFormatRow.Controls.Add(group);
            FitLabel();
        }
        var bitrateGroup=bitrate.Parent!;
        var rateGroup=rate.Parent!;
        var channelGroup=inputs["Channels"].Parent!;
        var bitrateLabel=bitrateGroup.Controls.OfType<Label>().First();
        var rateLabel=rateGroup.Controls.OfType<Label>().First();
        void FitRate()
        {
            // Both rows are 570 px wide and their rightmost buttons have a 3 px right margin.
            // PCM and FLAC replace the bitrate editor in the same space.
            int bitrateWidth=bitrateLabel.Width+bitrate.Width+bitrate.Margin.Horizontal;
            int remaining=audioFormatRow.ClientSize.Width-bitrateWidth-channelGroup.Width
                -bitrateGroup.Margin.Horizontal-rateGroup.Margin.Horizontal-channelGroup.Margin.Horizontal
                -rateLabel.Width-rate.Margin.Horizontal;
            rate.Width=Math.Max(minimumRateWidth,remaining);
        }
        audioFormatRow.SizeChanged+=(_,_)=>FitRate();
        bitrateLabel.SizeChanged+=(_,_)=>FitRate();
        channelGroup.SizeChanged+=(_,_)=>FitRate();
        rateLabel.SizeChanged+=(_,_)=>FitRate();
        FitRate();
    }
    void InitializeAudioChoiceButtons(string key)
    {
        var value=(AppComboBox)inputs[key];
        value.Visible=false;value.TabStop=false;
        foreach(object option in value.Items)
        {
            var button=new RadioButton
            {
                Text=value.GetItemText(option),Tag=option,Appearance=Appearance.Button,
                TextAlign=ContentAlignment.MiddleCenter,Size=new Size(72,32),
                Margin=new Padding(1,3,3,3),
                Font=value.Font,Checked=Equals(value.SelectedItem,option)
            };
            button.CheckedChanged+=(_,_)=>{if(button.Checked&&!Equals(value.SelectedItem,option))value.SelectedItem=option;};
            value.FontChanged+=(_,_)=>button.Font=value.Font;
            value.Parent!.Controls.Add(button);
        }
        value.SelectedIndexChanged+=(_,_)=>RefreshAudioChoiceButtons();
        value.EnabledChanged+=(_,_)=>RefreshAudioChoiceButtons();
        RefreshAudioChoiceButtons();
    }
    void RefreshAudioChoiceButtons()
    {
        var value=(AppComboBox)inputs["AudioCodec"];
        foreach(var button in value.Parent!.Controls.OfType<RadioButton>())
        {
            button.Text=value.GetItemText(button.Tag);
            button.Enabled=value.Enabled&&(value.ItemEnabled?.Invoke(button.Tag!)??true);
            button.Checked=Equals(value.SelectedItem,button.Tag);
        }
    }
    void NormalizeAudioChoices()
    {
        if(normalizingAudio||changingLanguage||!inputs.ContainsKey("Channels"))return;normalizingAudio=true;
        try
        {
            bool only=settings.CaptureTarget=="Audio";string container=S("Container");
            var codec=(AppComboBox)inputs["AudioCodec"];var rate=(AppComboBox)inputs["SampleRate"];var bitrate=(AppComboBox)inputs["Bitrate"];
            codec.ItemEnabled=item=>AudioEncodingOptions.Supports(item.ToString()??"",S("Container"),settings.CaptureTarget=="Audio");
            string selected=AudioEncodingOptions.Select(S("AudioCodec"),container,only);if(S("AudioCodec")!=selected)codec.SelectedItem=selected;
            if(only)settings.AudioCodec=selected;
            var channelBox=(AppComboBox)inputs["Channels"];
            bool CanSelect(int count)=>AudioChannelLayout.CanSelect(S("AudioCodec"),count,S("Container"),settings.CaptureTarget=="Audio");
            channelBox.ItemEnabled=item=>changingLanguage||item is LocalizedChoice choice&&CanSelect(AudioChannelLayout.Count(choice.Value));
            if(!CanSelect(AudioChannelLayout.Count(S("Channels"))))channelBox.SelectedIndex=0;
            rate.ItemEnabled=item=>AudioEncodingOptions.SupportsRate(S("AudioCodec"),int.Parse(item.ToString()!));
            if(!AudioEncodingOptions.SupportsRate(selected,int.Parse(S("SampleRate"))))rate.SelectedItem="48000";
            string prior=bitrate.SelectedItem?.ToString()??AudioEncodingOptions.DefaultBitrate.ToString();var choices=AudioEncodingOptions.BitrateChoices(selected);
            if(!bitrate.Items.Cast<string>().SequenceEqual(choices))
            {
                // Opus has no 256 or 320 kbps. Restore that choice afterwards unless the user picked another one.
                string next=prior;
                if(!choices.Contains(prior))
                {
                    next=choices.MinBy(choice=>Math.Abs(int.Parse(choice)-int.Parse(prior)))!;
                    loweredBitrate=(prior,next);
                }
                else
                {
                    if(loweredBitrate is {} lowered&&lowered.Lowered==prior&&choices.Contains(lowered.Chosen))next=lowered.Chosen;
                    loweredBitrate=null;
                }
                bitrate.BeginUpdate();try{bitrate.Items.Clear();bitrate.Items.AddRange(choices);bitrate.SelectedItem=next;}finally{bitrate.EndUpdate();}
            }
            bool CanSelectBitrate(object item)=>AudioEncodingOptions.SupportsBitrate(S("AudioCodec"),
                int.Parse(S("SampleRate")),AudioChannelLayout.Count(S("Channels")),int.Parse(item.ToString()!));
            bitrate.ItemEnabled=CanSelectBitrate;
            int current=int.Parse(S("Bitrate"));
            if(!CanSelectBitrate(current))
                bitrate.SelectedItem=bitrate.Items.Cast<string>().Where(CanSelectBitrate).OrderBy(x=>Math.Abs(int.Parse(x)-current)).First();
            bool fixedDepth=AudioEncodingOptions.Lossless(selected);
            bitrate.Parent!.Controls.OfType<Label>().First().Text=L.T(fixedDepth?"audio.pcmDepth":"ui.044");
            bitrate.Visible=!fixedDepth;
            pcmDepth.Visible=fixedDepth;
            codec.Invalidate();rate.Invalidate();bitrate.Invalidate();channelBox.Invalidate();
        }
        finally{normalizingAudio=false;RefreshAudioChoiceButtons();}
    }
}
