namespace FreedomSnapRec;
internal sealed class Av1AdvancedForm:Form
{
    internal readonly EncodingSpeedEditor speed;
    internal readonly Av1TuningEditor tuning;
    internal readonly Av1AmdEditor? amd;
    string draftHdrChroma="420";readonly Settings config;readonly HelpService help=new();
    internal readonly ComboBox profile=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285,Enabled=false};
    internal readonly ComboBox chroma=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    internal readonly ComboBox depth=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    readonly ComboBox bframes=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]internal int BFramesValue{get;private set;}
    internal readonly CheckBox hdr=new(){AutoSize=true};
    internal bool HdrValue;
    internal readonly HdrConversionEditor conversion;
    internal readonly HdrOutputEditor hdrOutput;
    readonly Label phase=new(){AutoSize=true,MaximumSize=new Size(555,0),Margin=new Padding(0,5,0,8)};
    internal readonly Button Reset=new(){AutoSize=true};readonly Button apply=new(){AutoSize=true,MinimumSize=new Size(130,34)};
    readonly Label status=new(){AutoSize=true,MaximumSize=new Size(555,0)};
    string draftChroma,autoText;int draftDepth,draftBFrames,inspection;bool syncing,validating;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]internal string ChromaValue{get;private set;}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]internal int BitDepthValue{get;private set;}
    internal Av1AdvancedForm(Settings settings)
    {
        config=settings.Snapshot();draftHdrChroma=HdrChromaOptions.Stored(config);HdrValue=config.Av1Hdr;hdr.Checked=HdrValue;draftChroma=ChromaValue=Av1AdvancedOptions.NormalizeChroma(config.Av1Chroma);draftDepth=BitDepthValue=config.Av1BitDepth==10?10:8;autoText=L.T("advanced.autoChecking");
        string mode=config.EncodingMode=="Automatic"?L.T("ui.000"):config.DirectEncoder=="CPU"?"CPU(SW)":config.DirectEncoder+" (HW)";
        Text=L.T("advanced.title","AV1",mode);Font=new Font("맑은 고딕",11);StartPosition=FormStartPosition.CenterParent;ClientSize=new(600,Math.Min(GpuEncodingSpeed.FieldFor(config) is not null?700:850,Math.Max(480,Screen.FromPoint(Cursor.Position).WorkingArea.Height-50)));MinimumSize=Size;MaximumSize=Size;MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;
        var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(16),AutoScroll=true};Controls.Add(body);
        string encoder=Av1AdvancedOptions.Encoder(config);string display=encoder switch{"libsvtav1"=>"SVT-AV1 (libsvtav1)","libaom-av1"=>"libaom-av1","librav1e"=>"rav1e (librav1e)","av1_amf"=>"AMD AMF (av1_amf)","av1_nvenc"=>"NVIDIA NVENC (av1_nvenc)","av1_qsv"=>"Intel QSV (av1_qsv)",_=>encoder};
        if(config.EncodingMode=="Automatic")display="Windows / Media Foundation → "+display;
        body.Controls.Add(AdvancedEncodingHeader.Create(L.T("advanced.encoder",display),Reset));
        speed=new EncodingSpeedEditor(config,help);speed.Visible=!Av1AmdOptions.Uses(config);body.Controls.Add(speed);
        if(Av1AmdOptions.Uses(config))
        {
            amd=new Av1AmdEditor(config,help);
            body.Controls.Add(amd.QualityRow);
            amd.Changed+=async()=>{if(!validating)await RefreshAutoAsync();};
        }
        void Row(string title,string topic,Control input){var row=new FlowLayoutPanel{Width=555,Height=43,WrapContents=false,Margin=Padding.Empty};row.Controls.Add(new Label{Text=L.T(title),Width=160,Height=32,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty});row.Controls.Add(input);help.Add(row,topic,L.T(title),L.T(topic+".summary"));body.Controls.Add(row);}
        ((AppComboBox)chroma).ItemEnabled=item=>!HdrRecordingOptions.Enabled(Draft())||HdrChromaOptions.Choices(Draft()).Contains(((string)item).Replace(":",""));chroma.Items.AddRange(["4:2:0","4:2:2","4:4:4"]);depth.Items.AddRange(["8 bit (SDR)","10 bit (SDR)"]);
        Row("advanced.profile","av1_profile",profile);Row("advanced.chroma","av1_chroma",chroma);Row("advanced.depth","av1_depth",depth);
        tuning=new Av1TuningEditor(config,help);tuning.Visible=GpuEncodingSpeed.FieldFor(config) is null;body.Controls.Add(tuning);
        if(amd is not null)body.Controls.Add(amd);
        tuning.Changed+=async()=>{if(!validating)await RefreshAutoAsync();};
        hdr.Text=L.T("av1.hdrExperimental");Row("hdr.label","av1_hdr",hdr);
        hdrOutput=new(config);hdrOutput.AddFormatRows(body);hdrOutput.Changed+=RefreshView;
        conversion=new HdrConversionEditor(config,help);
        hdr.CheckedChanged+=async(_,_)=>{if(syncing)return;await RefreshAutoAsync();};
        // Keep encoder-specific explanatory text together beneath both HDR rows.
        body.Controls.Add(tuning.Notice);tuning.Notice.Visible=GpuEncodingSpeed.FieldFor(config) is null;
        if(amd is not null)body.Controls.Add(amd.Notice);
        body.Controls.Add(phase);body.Controls.Add(status);body.Controls.Add(conversion);
        chroma.SelectedIndexChanged+=async(_,_)=>{if(syncing||!chroma.Enabled)return;if(HdrRecordingOptions.Enabled(Draft())){draftHdrChroma=chroma.SelectedIndex switch{1=>"422",2=>"444",_=>"420"};RefreshView();return;}draftChroma=chroma.SelectedIndex switch{1=>"422",2=>"444",_=>"420"};await RefreshAutoAsync();};
        depth.SelectedIndexChanged+=async(_,_)=>{if(syncing||!depth.Enabled)return;draftDepth=depth.SelectedIndex==1?10:8;await RefreshAutoAsync();};
        speed.Changed+=async()=>{tuning.RefreshAvailability();if(!validating)await RefreshAutoAsync();};
        Reset.Click+=async(_,_)=>{hdr.Checked=false;hdrOutput.Reset();conversion.ResetChoice();draftChroma="420";draftHdrChroma="420";draftDepth=8;if(bframes.Items.Count>0)draftBFrames=0;if(amd is not null)amd.Reset();else{tuning.Reset();speed.ResetChoice();}status.Text="";await RefreshAutoAsync();};
        if(Av1AdvancedOptions.CanChangeBFrames(config))
        {
            bframes.Items.AddRange([0,1,2,3]);draftBFrames=Math.Clamp(config.Av1NvidiaBFrames,0,3);
            bframes.SelectedIndexChanged+=(_,_)=>{if(!syncing&&bframes.SelectedItem is int count)draftBFrames=count;};
            Row("advanced.bframes","av1_nvenc_bframes",bframes);
        }
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=52,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(12,5,12,5)};var cancel=new Button{Text=L.T("settings.cancel"),DialogResult=DialogResult.Cancel,AutoSize=true,MinimumSize=new Size(100,34)};
        apply.Text=L.T("advanced.apply");apply.Click+=async(_,_)=>await ApplyAsync();footer.Controls.Add(cancel);footer.Controls.Add(new Panel{Width=90,Height=1});footer.Controls.Add(apply);Controls.Add(footer);AcceptButton=apply;CancelButton=cancel;
        AdvancedComboItems.RefreshAfterClose(this,RefreshView,chroma,depth,bframes,speed.Choice);
        _=RefreshAutoAsync(cachedOnly:true);
        Shown+=async(_,_)=>await RefreshAutoAsync();FormClosed+=(_,_)=>inspection++;
        var theme=new ThemeStyler(this);theme.ApplySettingsDefaults();Disposed+=(_,_)=>help.Dispose();
    }
    internal Settings Draft(){var s=config.Snapshot();s.Av1HdrChroma=draftHdrChroma;s.HdrConversionGpu=conversion.Value;s.Av1Hdr=hdr.Checked;s.Av1Chroma=draftChroma;s.Av1BitDepth=draftDepth;s.Av1NvidiaBFrames=bframes.Items.Count>0?draftBFrames:config.Av1NvidiaBFrames;hdrOutput.ApplyFormat(s);return s;}
    void RefreshView()
    {
        if(chroma.DroppedDown||depth.DroppedDown||bframes.DroppedDown||speed.Choice.DroppedDown)return;
        syncing=true;try{conversion.RefreshState(HdrRecordingOptions.Enabled(Draft()),validating);speed.SetBusy(validating);tuning.SetBusy(validating);amd?.SetBusy(validating);var s=Draft();bool hdrActive=HdrRecordingOptions.Enabled(s);hdrOutput.Refresh(s,validating);string formatName=HdrOutputOptions.FormatName(s);hdr.Enabled=!validating&&(HdrAv1Options.Available(s)||hdrActive);string depthLabel=hdrActive?$"10 bit ({formatName})":"10 bit (SDR)";if(!Equals(depth.Items[1],depthLabel))depth.Items[1]=depthLabel;phase.Text=HdrPhase(s,hdrActive);AdvancedComboItems.Update(profile,[hdrActive?$"{HdrChromaOptions.Av1Profile(s)} ({formatName})":autoText],0);chroma.SelectedIndex=hdrActive?HdrChromaOptions.Index(HdrChromaOptions.Effective(s)):Av1AdvancedOptions.EffectiveChroma(s) switch{"422"=>1,"444"=>2,_=>0};depth.SelectedIndex=hdrActive||Av1AdvancedOptions.EffectiveDepth(s)==10?1:0;chroma.Enabled=!validating&&(hdrActive?HdrChromaOptions.Choices(s).Length>1:Av1AdvancedOptions.CanChangeChroma(s));depth.Enabled=!validating&&!hdrActive&&Av1AdvancedOptions.CanChange(s);if(bframes.Items.Count>0)bframes.SelectedItem=draftBFrames;bframes.Enabled=!validating&&Av1AdvancedOptions.CanChangeBFrames(s);Reset.Enabled=!validating;}finally{syncing=false;}
    }
    static string HdrPhase(Settings s,bool active)
    {
        if(!active)return L.T("av1.phase");
        bool hlg=HdrOutputOptions.Hlg(s);
        string transfer=hlg?"HLG":"PQ";
        string encoder=Av1SoftwareOptions.Normalize(s.Av1SoftwareEncoder);
        return s.DirectEncoder switch
        {
            "NVIDIA"=>L.T("hdr.nvidiaAv1Phase"),
            "AMD"=>L.T("av1.hdrAmdPhase",transfer),
            _=>L.T(hlg||encoder=="SVT-AV1"?"av1.hdrPhase":"av1.hdrContainerPhase",encoder,transfer).Replace("Main",HdrChromaOptions.Av1Profile(s)).Replace("4:2:0",HdrChromaOptions.Label(HdrChromaOptions.Effective(s)))
        };
    }

    async Task RefreshAutoAsync(bool cachedOnly=false)
    {
        int version=++inspection;RefreshView();
        if(HdrRecordingOptions.Enabled(Draft()))return;
        try
        {
            var s=Draft();
            var task=cachedOnly?Av1Inspection.Completed(s):Av1Inspection.Inspect(s);
            if(task is null)return;
            var result=await task;if(IsDisposed||Disposing||(!cachedOnly&&!Visible)||version!=inspection)return;
            autoText=L.T("advanced.autoCurrent",result.Profile);
        }
        catch(Exception e){if(IsDisposed||Disposing||(!cachedOnly&&!Visible)||version!=inspection)return;autoText=L.T("advanced.autoUnknown");profile.AccessibleDescription=e.Message;}
        RefreshView();
    }
    async Task ApplyAsync()
    {
        if(AdvancedRecordingDraft.TryAcceptRecording(this))return;
        if(validating)return;var s=AdvancedRecordingDraft.ReadCurrent(this);validating=true;apply.Enabled=false;RefreshView();status.Text=L.T("advanced.checking");
        try{if(HdrRecordingOptions.Enabled(s)){if(s.DirectEncoder=="NVIDIA")await HdrNvidiaOptions.Check(s);else await HdrAv1Probe.Check(s);}else if(s.EncodingMode=="Automatic")await AutomaticOverlayEncoding.Resolve(s);else await EncoderPreflight.Shared.Resolve(s);if(IsDisposed||Disposing||!Visible)return;HdrValue=s.Av1Hdr;ChromaValue=s.Av1Chroma;BitDepthValue=s.Av1BitDepth;BFramesValue=s.Av1NvidiaBFrames;AdvancedRecordingDraft.AcceptValidated(this,s);DialogResult=DialogResult.OK;}
        catch(Exception e){if(!IsDisposed&&!Disposing&&Visible){status.Text=L.T("advanced.failed");HelpService.ShowText(this,L.T(s.Av1Hdr?"hdr.label":"advanced.profile"),e.Message);}}
        finally{if(!IsDisposed&&!Disposing){validating=false;apply.Enabled=true;RefreshView();}}
    }
}
