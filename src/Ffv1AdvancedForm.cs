namespace FreedomSnapRec;
internal sealed class Ffv1AdvancedForm:Form
{
    readonly HdrConversionEditor conversion;
    readonly HdrOutputEditor hdrOutput;
    readonly Settings config;readonly HelpService help=new();
    internal Settings Result;
    internal readonly ComboBox slices=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    internal readonly ComboBox coder=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    internal readonly ComboBox context=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    internal readonly LiveNumericUpDown gpuDepth=new(){Width=90,Minimum=1,Maximum=16};
    internal readonly CheckBox crc=new(){AutoSize=true};
    readonly CheckBox hdr=new(){AutoSize=true};
    readonly CheckBox fp16=new(){AutoSize=true};
    bool fp16Verified,fp16Checking,fp16Checked;
    readonly Label fp16Status=new(){AutoSize=true,MaximumSize=new Size(555,0)};
    readonly ComboBox hdrChroma=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    readonly Label phase=new(){AutoSize=true,MaximumSize=new Size(555,0)};
    internal readonly Button Reset=new(){AutoSize=true};
    readonly Button apply=new(){AutoSize=true,MinimumSize=new Size(130,34)};
    readonly Label status=new(){AutoSize=true,MaximumSize=new Size(555,0)};bool validating;
    internal Ffv1AdvancedForm(Settings settings)
    {
        config=settings.Snapshot();Result=config.Snapshot();Text=L.T("advanced.title","FFV1",Ffv1VulkanOptions.Uses(config)?"GPU (Vulkan)":"CPU(SW)");Font=new Font("맑은 고딕",11);StartPosition=FormStartPosition.CenterParent;ClientSize=new(600,Ffv1VulkanOptions.Uses(config)?790:675);MinimumSize=Size;MaximumSize=Size;MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;
        var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(16),AutoScroll=true};Controls.Add(body);
        body.Controls.Add(AdvancedEncodingHeader.Create(L.T("advanced.encoder",Ffv1VulkanOptions.Uses(config)?"FFmpeg FFV1 Vulkan (ffv1_vulkan)":"FFmpeg FFV1 (ffv1)"),Reset));
        void Row(string title,string topic,Control input){var row=new FlowLayoutPanel{Width=555,Height=43,WrapContents=false,Margin=Padding.Empty};row.Controls.Add(new Label{Text=L.T(title),Width=160,Height=32,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty});row.Controls.Add(input);help.Add(row,topic,L.T(title),L.T(topic+".summary"));body.Controls.Add(row);}
        foreach(int value in Ffv1AdvancedOptions.SliceChoices)slices.Items.Add(new Choice(value,value==0?L.T("ffv1.slicesAuto"):value.ToString()));
        coder.Items.AddRange([new Choice(1,L.T("ffv1.rangeCustom")),new Choice(-2,L.T("ffv1.rangeDefault")),new Choice(0,"Golomb-Rice")]);
        context.Items.AddRange([new Choice(0,L.T("ffv1.contextSmall")),new Choice(1,L.T("ffv1.contextLarge"))]);crc.Text=L.T("ffv1.enabled");
        Row("ffv1.slices","ffv1_slices",slices);Row("ffv1.coder","ffv1_coder",coder);Row("ffv1.context","ffv1_context",context);Row("ffv1.crc","ffv1_crc",crc);
        gpuDepth.Visible=Ffv1VulkanOptions.Uses(config);if(gpuDepth.Visible)Row("gpu.asyncDepth","ffv1_gpu_depth",gpuDepth);
        hdr.Text=L.T("hdr.output.enable");
        hdr.Enabled=HdrFfv1Options.Available(config);
        Row("hdr.label","hdr_recording",hdr);
        hdrChroma.Items.AddRange(["4:2:0","4:4:4"]);
        if(!Ffv1VulkanOptions.Uses(config))hdrChroma.Items.Add(L.T("ffv1.hdrRgb"));
        Row("ffv1.hdrChroma","ffv1_hdr_format",hdrChroma);
        body.Controls.Add(phase);
        fp16.Text=L.T("ffv1.fp16Option");
        body.Controls.Add(fp16);
        body.Controls.Add(fp16Status);
        hdrOutput=new(config);hdrOutput.AddFormatRows(body);hdrOutput.Changed+=RefreshHdrControls;
        conversion=new HdrConversionEditor(config,help,topGap:false);
        var conversionGap=new Panel{Width=1,Height=Font.Height,Margin=Padding.Empty};
        body.Controls.Add(conversionGap);
        body.Controls.Add(conversion);
        hdr.CheckedChanged+=(_,_)=>{RefreshHdrControls();if(Visible)_=ProbeFp16Async();};
        fp16.CheckedChanged+=(_,_)=>RefreshHdrControls();
        Shown+=(_,_)=>_=ProbeFp16Async();
        hdrChroma.SelectedIndexChanged+=(_,_)=>RefreshHdrControls();
        if(Ffv1VulkanOptions.Uses(config))
        {
            var performance=new FlowLayoutPanel{Width=555,Height=52,WrapContents=false,Margin=Padding.Empty};performance.Controls.Add(new Label{Text=L.T("ffv1.gpuPerformance"),AutoSize=true,MaximumSize=new Size(495,0),Margin=new Padding(0,3,5,0)});help.Add(performance,"ffv1_gpu_performance",L.T("ffv1.gpuPerformance"),L.T("ffv1_gpu_performance.summary"));body.Controls.Add(performance);
        }
        body.Controls.Add(status);
        void LoadValues(Settings s){Select(slices,Ffv1AdvancedOptions.Slices(s.Ffv1Slices));Select(coder,Ffv1AdvancedOptions.Coder(s.Ffv1Coder));Select(context,Ffv1AdvancedOptions.Context(s.Ffv1Context));crc.Checked=s.Ffv1Crc;hdr.Checked=s.Ffv1Hdr;fp16.Checked=s.Ffv1PreserveScRgb&&Ffv1VulkanOptions.Uses(config)&&config.Ffv1VulkanDevice.StartsWith("NVIDIA ",StringComparison.OrdinalIgnoreCase);hdrChroma.SelectedIndex=s.Ffv1HdrChroma=="444"?1:s.Ffv1HdrChroma=="RGB"&&hdrChroma.Items.Count>2?2:0;RefreshHdrControls();gpuDepth.Value=Ffv1VulkanOptions.Depth(s.Ffv1GpuAsyncDepth);}
        LoadValues(config);Reset.Click+=(_,_)=>{if(validating)return;var defaults=config.Snapshot();defaults.Ffv1Slices=0;defaults.Ffv1Coder=1;defaults.Ffv1Context=0;defaults.Ffv1Crc=true;defaults.Ffv1Hdr=false;defaults.Ffv1PreserveScRgb=false;defaults.Ffv1HdrChroma="420";defaults.Ffv1GpuAsyncDepth=Ffv1VulkanOptions.Uses(config)?2:config.Ffv1GpuAsyncDepth;hdrOutput.Reset();LoadValues(defaults);if(HdrFfv1Options.Available(config))conversion.ResetChoice();status.Text="";};
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=52,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(12,5,12,5)};var cancel=new Button{Text=L.T("settings.cancel"),DialogResult=DialogResult.Cancel,AutoSize=true,MinimumSize=new Size(100,34)};
        apply.Text=L.T("advanced.apply");apply.Click+=async(_,_)=>await ApplyAsync();footer.Controls.Add(cancel);footer.Controls.Add(new Panel{Width=90,Height=1});footer.Controls.Add(apply);Controls.Add(footer);AcceptButton=apply;CancelButton=cancel;
        _=ProbeFp16Async(cachedOnly:true);
        var theme=new ThemeStyler(this);theme.ApplySettingsDefaults();Disposed+=(_,_)=>help.Dispose();
    }
    void RefreshHdrControls()
    {
        bool available=HdrFfv1Options.Available(config);
        bool active=available&&hdr.Checked;
        bool preserve=active&&fp16.Checked&&CanProbeFp16();
        hdr.Enabled=available&&!validating;
        fp16.Enabled=active&&fp16Verified&&!validating;
        fp16Status.Visible=active&&(fp16Checking||fp16Checked&&!fp16Verified);
        hdrChroma.Enabled=active&&!preserve&&!validating;
        conversion.RefreshState(active&&!preserve&&hdrChroma.SelectedIndex!=2,validating);
        if(hdrChroma.SelectedIndex>=0)hdrOutput.Refresh(Draft(),validating);
        phase.Text=L.T(!available?"ffv1.hdrUnavailable":preserve?"ffv1.fp16Phase":hdr.Checked?Ffv1VulkanOptions.Uses(config)&&hdrChroma.SelectedIndex==0?"ffv1.hdrVulkan420":"ffv1.hdrPhase":Ffv1VulkanOptions.Uses(config)?"ffv1.gpuPhase":"ffv1.phase");
    }
    bool CanProbeFp16()
    {
        var s=config.Snapshot();
        s.Ffv1Hdr=hdr.Checked;
        return HdrFfv1Options.SupportsFp16(s);
    }

    async Task ProbeFp16Async(bool cachedOnly=false)
    {
        if(fp16Checking||fp16Checked||!CanProbeFp16())return;
        var draft=Draft();
        draft.Ffv1PreserveScRgb=true;
        if(cachedOnly)
        {
            if(HdrFfv1Options.Fp16Verified(draft)){fp16Checked=fp16Verified=true;RefreshHdrControls();}
            return;
        }
        fp16Checking=true;
        fp16Status.Text=L.T("advanced.checking");
        RefreshHdrControls();
        try{await HdrFfv1Options.Check(draft);fp16Verified=true;}
        catch(Exception){if(!IsDisposed&&!Disposing){fp16.Checked=false;fp16Status.Text=L.T("ffv1.fp16Unavailable");}}
        finally
        {
            fp16Checking=false;fp16Checked=true;
            if(!IsDisposed&&!Disposing)RefreshHdrControls();
        }
    }

    static void Select(ComboBox combo,int value){for(int i=0;i<combo.Items.Count;i++)if(((Choice)combo.Items[i]!).Id==value){combo.SelectedIndex=i;return;}}
    internal Settings Draft(){var s=config.Snapshot();s.Ffv1Slices=((Choice)slices.SelectedItem!).Id;s.Ffv1Coder=((Choice)coder.SelectedItem!).Id;s.Ffv1Context=((Choice)context.SelectedItem!).Id;s.Ffv1Crc=crc.Checked;s.Ffv1Hdr=hdr.Checked;s.Ffv1PreserveScRgb=fp16.Checked;s.HdrConversionGpu=conversion.Value;s.Ffv1HdrChroma=hdrChroma.SelectedIndex switch{1=>"444",2=>"RGB",_=>"420"};s.Ffv1GpuAsyncDepth=(int)gpuDepth.Value;hdrOutput.ApplyFormat(s);return s;}
    async Task ApplyAsync()
    {
        if(AdvancedRecordingDraft.TryAcceptRecording(this))return;
        if(validating)return;var draft=AdvancedRecordingDraft.ReadCurrent(this);validating=true;apply.Enabled=Reset.Enabled=slices.Enabled=coder.Enabled=context.Enabled=crc.Enabled=gpuDepth.Enabled=false;RefreshHdrControls();status.Text=L.T("advanced.checking");
        try{if(HdrFfv1Options.Enabled(draft))await HdrFfv1Options.Check(draft);else await Task.Run(()=>EncoderPreflight.Shared.Resolve(draft));if(IsDisposed||Disposing||!Visible)return;Result=draft;AdvancedRecordingDraft.AcceptValidated(this,draft);DialogResult=DialogResult.OK;}
        catch(Exception e){if(!IsDisposed&&!Disposing&&Visible){status.Text=L.T("advanced.failed");HelpService.ShowText(this,L.T("ffv1.title"),e.Message);}}
        finally{if(!IsDisposed&&!Disposing){validating=false;apply.Enabled=Reset.Enabled=slices.Enabled=coder.Enabled=context.Enabled=crc.Enabled=gpuDepth.Enabled=true;RefreshHdrControls();}}
    }
    sealed record Choice(int Id,string Display){public override string ToString()=>Display;}
}
