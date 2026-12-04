namespace FreedomSnapRec;
internal sealed class H264AdvancedForm:Form
{
    internal readonly EncodingSpeedEditor speed;
    internal readonly HdrConversionEditor conversion;
    internal readonly HdrOutputEditor hdrOutput;
    readonly CheckBox hdr=new(){AutoSize=true};
    internal bool HdrValue;
    string draftHdrChroma="420";readonly Settings config;
    readonly HelpService help=new();
    readonly ComboBox profile=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    readonly ComboBox chroma=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    internal readonly ComboBox depth=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    internal readonly ComboBox bframes=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    readonly Label bframesStatus=new(){AutoSize=true,MaximumSize=new Size(555,0),Margin=new Padding(0,3,0,8)};
    bool bframesReady;int bframesInspection,draftBFrames;int[] supportedBFrames=[0];
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int BFramesValue{get;private set;}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int BitDepthValue{get;private set;}
    internal readonly Button Reset=new(){AutoSize=true};
    internal Task WarmupTask=Task.CompletedTask;int warmupVersion,capabilityInspection;
    readonly Button apply=new(){AutoSize=true,MinimumSize=new Size(130,34)};
    readonly Label status=new(){AutoSize=true,MaximumSize=new Size(555,0)};
    readonly Label chromaStatus=new(){AutoSize=true,MaximumSize=new Size(555,0),Margin=new Padding(0,5,0,8)};
    bool validating,syncing,capabilityReady,can444,can422,can422At10,can444At10,can10;int inspectionVersion;
    string draftProfile,draftChroma,autoText;int draftDepth;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string Value{get;private set;}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string ChromaValue{get;private set;}
    internal H264AdvancedForm(Settings settings)
    {
        config=settings.Snapshot();draftHdrChroma=HdrChromaOptions.Stored(config);HdrValue=hdr.Checked=config.H264Hdr;BitDepthValue=draftDepth=config.H264BitDepth==10?10:8;Value=draftProfile=H264AdvancedOptions.Normalize(config.H264Profile);ChromaValue=draftChroma=H264AdvancedOptions.NormalizeChroma(config.H264Chroma);autoText=L.T("advanced.autoChecking");BFramesValue=draftBFrames=H264BFrames.Normalize(config.H264BFrames);
        string mode=config.EncodingMode=="Automatic"?L.T("ui.000"):config.DirectEncoder=="CPU"?"CPU(SW)":config.DirectEncoder+" (HW)";
        Text=L.T("advanced.title","H264",mode);Font=new Font("맑은 고딕",11);StartPosition=FormStartPosition.CenterParent;
        ClientSize=new Size(600,620);MinimumSize=Size;MaximumSize=Size;MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;
        var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(16),AutoScroll=true};Controls.Add(body);
        string encoder=H264AdvancedOptions.Encoder(config);string display=encoder switch{"h264_mf"=>config.EncodingMode=="Automatic"?"Windows / Media Foundation (h264_mf)":"Windows SW (h264_mf)","libopenh264"=>"OpenH264 (libopenh264)","libx264"=>"x264 (libx264)","h264_amf"=>"AMD AMF (h264_amf)","h264_nvenc"=>"NVIDIA NVENC (h264_nvenc)","h264_qsv"=>"Intel QSV (h264_qsv)",_=>encoder};
        if(config.EncodingMode=="Automatic"&&config.KeyframeInterval>0)display+=" → OpenH264 (libopenh264)";
        body.Controls.Add(AdvancedEncodingHeader.Create(L.T("advanced.encoder",display),Reset));
        speed=new EncodingSpeedEditor(config,help);body.Controls.Add(speed);
        void Row(string label,string topic,Control input)
        {
            var row=new FlowLayoutPanel{Width=555,Height=43,WrapContents=false,Margin=Padding.Empty};row.Controls.Add(new Label{Text=label,Width=160,Height=32,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty});row.Controls.Add(input);help.Add(row,topic,label,L.T(topic+".summary"));body.Controls.Add(row);
        }
        Row(L.T("advanced.profile"),"advanced_profile",profile);
        Row(L.T("advanced.chroma"),"advanced_chroma",chroma);
        depth.Items.AddRange(["8 bit (SDR)","10 bit (SDR)"]);Row(L.T("advanced.depth"),"advanced_depth",depth);
        Row(L.T("advanced.bframes"),"advanced_bframes",bframes);
        body.Controls.Add(chromaStatus);body.Controls.Add(bframesStatus);body.Controls.Add(new Label{Text=L.T("advanced.phase"),AutoSize=true,MaximumSize=new Size(555,0),Margin=new Padding(0,3,0,8)});body.Controls.Add(status);
        hdr.Text=L.T("hdr.output.enable");Row(L.T("hdr.label"),"hdr_recording",hdr);
        hdrOutput=new(config);hdrOutput.AddFormatRows(body);hdrOutput.Changed+=RefreshView;
        conversion=new HdrConversionEditor(config,help);
        body.Controls.Add(conversion);
        hdr.CheckedChanged+=async(_,_)=>
        {
            if(syncing)return;
            inspectionVersion++;bframesInspection++;warmupVersion++;capabilityInspection++;
            RefreshView();
            if(!HdrH264Options.Enabled(Draft()))await InitializeInspectionAsync();
        };
        profile.SelectedIndexChanged+=async(_,_)=>{if(syncing||!profile.Enabled)return;draftProfile=((ProfileChoice)profile.SelectedItem!).Id;RefreshView();await RefreshBFramesAsync();await RefreshAutoAsync();};
        chroma.SelectedIndexChanged+=async(_,_)=>{if(syncing||!chroma.Enabled)return;if(HdrRecordingOptions.Enabled(Draft())){draftHdrChroma=((string)chroma.SelectedItem!).Replace(":","");RefreshView();return;}draftChroma=((string)chroma.SelectedItem!).Replace(":","");if(!SupportsTenBit(draftChroma))draftDepth=8;RefreshView();await RefreshBFramesAsync();await RefreshAutoAsync();};
        depth.SelectedIndexChanged+=async(_,_)=>{if(syncing||!depth.Enabled)return;draftDepth=depth.SelectedIndex==1?10:8;RefreshView();await RefreshBFramesAsync();await RefreshAutoAsync();};
        bframes.SelectedIndexChanged+=async(_,_)=>{if(syncing||!bframes.Enabled||bframes.SelectedItem is not int value)return;draftBFrames=value;RefreshView();await RefreshAutoAsync();};
        speed.Changed+=async()=>{if(validating)return;await RefreshBFramesAsync();await RefreshAutoAsync();};
        Reset.Click+=async(_,_)=>await ResetOptionsAsync();
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=52,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(12,5,12,5)};
        var cancel=new Button{Text=L.T("settings.cancel"),DialogResult=DialogResult.Cancel,AutoSize=true,MinimumSize=new Size(100,34)};apply.Text=L.T("advanced.apply");apply.Click+=async(_,_)=>await ApplyAsync();footer.Controls.Add(cancel);footer.Controls.Add(new Panel{Width=90,Height=1});footer.Controls.Add(apply);Controls.Add(footer);AcceptButton=apply;CancelButton=cancel;
        AdvancedComboItems.RefreshAfterClose(this,RefreshView,profile,chroma,depth,bframes,speed.Choice);
        _=InspectAsync(cachedOnly:true);
        _=RefreshBFramesAsync(cachedOnly:true);
        _=RefreshAutoAsync(cachedOnly:true);
        RefreshView();
        Shown+=async(_,_)=>await InitializeInspectionAsync();FormClosed+=(_,_)=>{inspectionVersion++;bframesInspection++;warmupVersion++;capabilityInspection++;};
        var theme=new ThemeStyler(this);theme.ApplySettingsDefaults();Disposed+=(_,_)=>help.Dispose();
    }
    internal Settings Draft(){var s=config.Snapshot();s.H264HdrChroma=draftHdrChroma;s.H264Hdr=hdr.Checked;s.HdrConversionGpu=conversion.Value;s.H264Profile=draftProfile;s.H264Chroma=draftChroma;s.H264BFrames=draftBFrames;s.H264BitDepth=draftDepth;hdrOutput.ApplyFormat(s);return s;}
    void RefreshView()
    {
        if(profile.DroppedDown||chroma.DroppedDown||depth.DroppedDown||bframes.DroppedDown||speed.Choice.DroppedDown)return;
        syncing=true;
        try
        {
            Reset.Enabled=!validating;
            speed.SetBusy(validating);
            var s=Draft();
            bool hdrActive=HdrH264Options.Enabled(s);
            hdr.Enabled=!validating&&HdrH264Options.Available(s);
            conversion.RefreshState(hdrActive,validating);hdrOutput.Refresh(s,validating);
            string formatName=HdrOutputOptions.FormatName(s);
            var depthText=hdrActive?$"10 bit ({formatName})":"10 bit (SDR)";
            if(!Equals(depth.Items[1],depthText))depth.Items[1]=depthText;
            if(hdrActive)
            {
                var profileName=HdrH264Options.ProfileName(s);
                var chromaName=HdrH264Options.ChromaName(s);
                AdvancedComboItems.Update(profile,[new ProfileChoice(profileName,profileName+$" ({formatName})")],0);
                var hdrFormats=HdrChromaOptions.Choices(s);AdvancedComboItems.Update(chroma,hdrFormats.Select(HdrChromaOptions.Label).Cast<object>().ToArray(),Array.IndexOf(hdrFormats,HdrChromaOptions.Effective(s)));
                depth.SelectedIndex=1;
                bool change=H264BFrames.CanChange(s);
                AdvancedComboItems.Update(bframes,change?[0,1,2,3]:[0],change?H264BFrames.Value(s):0);
                profile.Enabled=depth.Enabled=false;chroma.Enabled=!validating&&hdrFormats.Length>1;bframes.Enabled=!validating&&change;
                chromaStatus.Text="";
                bframesStatus.Text=L.T("hdr.h264Fixed",profileName,chromaName,H264BFrames.Value(s)).Replace("HDR10",formatName);
                return;
            }
            string format=H264AdvancedOptions.EffectiveChroma(s),selected=H264AdvancedOptions.EffectiveProfile(s);
            var profiles=new List<ProfileChoice>{new("Auto",autoText),new("Baseline"),new("Main"),new("High")};
            if(selected=="High10")profiles.Add(new("High10","High 10"));
            if(selected=="High422")profiles.Add(new("High422","High 4:2:2"));
            if(selected=="High444")profiles.Add(new("High444","High 4:4:4 Predictive"));
            AdvancedComboItems.Update(profile,profiles.ToArray(),profiles.FindIndex(p=>p.Id==selected));
            profile.Enabled=!validating&&selected is not ("High10" or "High422" or "High444");

            var formats=new List<string>{"4:2:0"};
            if(can422&&H264AdvancedOptions.CanRequest422(s)||format=="422")formats.Add("4:2:2");
            if(can444||format=="444")formats.Add("4:4:4");
            int formatIndex=formats.IndexOf(format switch{"422"=>"4:2:2","444"=>"4:4:4",_=>"4:2:0"});
            AdvancedComboItems.Update(chroma,formats.ToArray(),formatIndex);
            chroma.Enabled=!validating&&capabilityReady&&formats.Count>1;
            bool depthSupported=H264AdvancedOptions.CanRequest10(s)&&(SupportsTenBit(format));
            depth.SelectedIndex=H264AdvancedOptions.EffectiveDepth(s)==10?1:0;
            depth.Enabled=!validating&&capabilityReady&&depthSupported;

            bool bchange=H264BFrames.CanChange(s);
            int effective=H264BFrames.Value(s);
            if(s.EncodingMode=="Automatic")AdvancedComboItems.Update(bframes,[L.T("advanced.automatic")],0);
            else
            {
                int[] values=bchange?(bframesReady?supportedBFrames:Enumerable.Range(0,H264BFrames.Maximum(s)+1).ToArray()):[0];
                AdvancedComboItems.Update(bframes,values.Cast<object>().ToArray(),Math.Max(0,Array.IndexOf(values,effective)));
            }
            bframes.Enabled=!validating&&bchange&&bframesReady&&supportedBFrames.Length>1;
            bframesStatus.Text=L.T(selected=="Baseline"?"advanced.bframesBaseline":!bchange?"advanced.bframesUnsupported":!bframesReady?"advanced.bframesChecking":supportedBFrames.Length==1?"advanced.bframesUnavailable":"advanced.bframesSupported");
            chromaStatus.Text=L.T(!H264AdvancedOptions.CanRequest444(s)?"advanced.chromaUnsupported":!capabilityReady?"advanced.chromaChecking":formats.Count==1?"advanced.chromaUnavailable":format=="444"?"advanced.chromaForced":format=="422"?"advanced.chroma422Forced":"advanced.chromaSupported");
        }
        finally{syncing=false;}
    }
    async Task InitializeInspectionAsync()
    {
        if(HdrH264Options.Enabled(Draft()))return;
        WarmupTask=WarmProfilesAsync();var current=RefreshBFramesAsync();if(!capabilityReady)await InspectAsync();await current;
        if(!IsDisposed&&!Disposing&&Visible)await RefreshAutoAsync();
    }
    async Task WarmProfilesAsync()
    {
        int version=++warmupVersion;var initial=Draft();if(!H264BFrames.Candidate(initial))return;
        foreach(string p in new[]{draftProfile,"Auto","Main","High"}.Distinct())
        {
            if(IsDisposed||Disposing||!Visible||version!=warmupVersion)return;var candidate=initial.Snapshot();candidate.H264Profile=p;
            try{await H264BFrames.Supported(candidate);}catch(Exception error){System.Diagnostics.Debug.WriteLine(error);}
        }
    }
    async Task ResetOptionsAsync()
    {
        if(validating)return;inspectionVersion++;bframesInspection++;capabilityReady=false;draftProfile="Auto";draftChroma="420";draftHdrChroma="420";draftBFrames=0;draftDepth=8;
        syncing=true;try{hdr.Checked=false;hdrOutput.Reset();if(HdrH264Options.Available(config))conversion.ResetChoice();}finally{syncing=false;}
        speed.ResetChoice();status.Text="";RefreshView();await InitializeInspectionAsync();
    }
    bool SupportsTenBit(string format)=>format switch{"422"=>can422At10,"444"=>can444At10,_=>can10};
    async Task InspectAsync(bool cachedOnly=false)
    {
        int version=++capabilityInspection;
        var snapshot=Draft();
        if(HdrH264Options.Enabled(snapshot))return;

        async Task<bool?> Check(bool required,string format,int depth,int expectedChroma)
        {
            if(IsDisposed||Disposing||version!=capabilityInspection)return null;
            if(!required)return false;
            var candidate=AdvancedOptionWarmup.H264Format(snapshot,format,depth);
            try
            {
                var task=cachedOnly?H264Inspection.Completed(candidate):H264Inspection.Inspect(candidate);
                if(task is null)return null;
                var result=await task;
                return result.Chroma==expectedChroma&&(H264AdvancedOptions.Field(result.Log,"bit_depth_luma_minus8")??0)==depth-8;
            }
            catch(Exception error)
            {
                if(!IsDisposed&&version==capabilityInspection)chromaStatus.AccessibleDescription=error.Message;
                return false;
            }
        }
        if(await Check(H264AdvancedOptions.CanRequest444(snapshot),"444",8,3) is not bool available444)return;
        if(await Check(H264AdvancedOptions.CanRequest422(snapshot),"422",8,2) is not bool available422)return;
        if(await Check(available422,"422",10,2) is not bool available422At10)return;
        bool testDepth=H264AdvancedOptions.CanRequest10(snapshot);
        if(await Check(available444&&testDepth,"444",10,3) is not bool available444At10)return;
        if(await Check(testDepth,"420",10,1) is not bool available10)return;
        if(IsDisposed||Disposing||(!cachedOnly&&!Visible)||version!=capabilityInspection)return;
        can444=available444;
        can422=available422;
        can422At10=available422At10;can444At10=available444At10;
        can10=available10;
        string previousChroma=draftChroma;
        int previousDepth=draftDepth;
        if(draftChroma=="444"&&H264AdvancedOptions.CanRequest444(snapshot)&&!can444||
           draftChroma=="422"&&H264AdvancedOptions.CanRequest422(snapshot)&&!can422)draftChroma="420";draftHdrChroma="420";
        if(draftDepth==10&&H264AdvancedOptions.CanRequest10(Draft())&&!SupportsTenBit(draftChroma))draftDepth=8;
        capabilityReady=true;
        RefreshView();
        if(!cachedOnly&&(previousChroma!=draftChroma||previousDepth!=draftDepth))await RefreshBFramesAsync();
    }
    async Task RefreshBFramesAsync(bool cachedOnly=false)
    {
        int version=++bframesInspection;var snapshot=Draft();
        if(HdrH264Options.Enabled(snapshot))return;
        if(H264BFrames.TryGetSupported(snapshot,out var cached)){supportedBFrames=cached;bframesReady=true;if(H264BFrames.CanChange(snapshot)&&!cached.Contains(H264BFrames.Value(snapshot)))draftBFrames=0;RefreshView();return;}
        if(cachedOnly)return;
        bframesReady=false;RefreshView();
        int[] values;try{values=await H264BFrames.Supported(snapshot);}
        catch(Exception error){values=[0];if(!IsDisposed)bframesStatus.AccessibleDescription=error.Message;}
        if(IsDisposed||Disposing||!Visible||version!=bframesInspection||validating)return;
        supportedBFrames=values;bframesReady=true;
        if(H264BFrames.CanChange(snapshot)&&!values.Contains(H264BFrames.Value(snapshot)))draftBFrames=0;
        RefreshView();
    }
    async Task RefreshAutoAsync(bool cachedOnly=false)
    {
        if(HdrH264Options.Enabled(Draft()))return;
        int version=++inspectionVersion;RefreshView();
        try
        {
            var s=Draft();s.H264Profile="Auto";
            var task=cachedOnly?H264Inspection.Completed(s):H264Inspection.Inspect(s);
            if(task is null)return;
            var result=await task;
            if(IsDisposed||Disposing||(!cachedOnly&&!Visible)||version!=inspectionVersion)return;
            autoText=L.T("advanced.autoCurrent",result.Profile);
        }
        catch(Exception error)
        {
            if(IsDisposed||Disposing||(!cachedOnly&&!Visible)||version!=inspectionVersion)return;
            autoText=L.T("advanced.autoUnknown");profile.AccessibleDescription=error.Message;
        }
        RefreshView();
    }
    async Task ApplyAsync()
    {
        if(AdvancedRecordingDraft.TryAcceptRecording(this))return;
        if(validating)return;var snapshot=AdvancedRecordingDraft.ReadCurrent(this);
        bool hdrActive=HdrH264Options.Enabled(snapshot);
        void Accept()
        {
            HdrValue=snapshot.H264Hdr;Value=snapshot.H264Profile;ChromaValue=snapshot.H264Chroma;
            BFramesValue=snapshot.H264BFrames;BitDepthValue=snapshot.H264BitDepth;AdvancedRecordingDraft.AcceptValidated(this,snapshot);DialogResult=DialogResult.OK;
        }
        if(!hdrActive&&!H264AdvancedOptions.Explicit(snapshot)&&!speed.Modified){Accept();return;}
        bframesInspection++;validating=true;apply.Enabled=false;RefreshView();status.Text=L.T("advanced.checking");
        try
        {
            if(hdrActive)await HdrEncoderProbe.Check(snapshot);
            else if(snapshot.EncodingMode=="Automatic")await AutomaticOverlayEncoding.Resolve(snapshot);
            else await EncoderPreflight.Shared.Resolve(snapshot);
            if(IsDisposed||Disposing||!Visible)return;Accept();
        }
        catch(Exception error){if(!IsDisposed&&!Disposing&&Visible){status.Text=L.T("advanced.failed");HelpService.ShowText(this,L.T("advanced.profile"),error.Message);}}
        finally{if(!IsDisposed&&!Disposing){validating=false;apply.Enabled=true;RefreshView();if(Visible&&!bframesReady)await RefreshBFramesAsync();}}
    }
    sealed record ProfileChoice(string Id,string? Display=null){public override string ToString()=>Display??Id;}
}
