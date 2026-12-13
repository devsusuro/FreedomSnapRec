namespace FreedomSnapRec;
internal sealed class H265AdvancedForm:Form
{
    internal readonly EncodingSpeedEditor speed;
    string draftHdrChroma="420";readonly Settings config;readonly HelpService help=new();
    internal readonly ComboBox profile=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    internal readonly ComboBox chroma=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    internal readonly ComboBox depth=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    internal readonly ComboBox bframes=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    readonly HashSet<(string Chroma,int Depth)> gpuFormats=[("420",8)];
    bool gpuFormatsReady;
    bool gpuFormatProbe=>config.DirectEncoder is "AMD" or "NVIDIA"&&H265AdvancedOptions.CanChangeDepth(config);
    readonly Label bframesStatus=new(){AutoSize=true,MaximumSize=new Size(555,0),Margin=new Padding(0,3,0,5)};
    internal Task WarmupTask=Task.CompletedTask;bool bframesReady;int bframesInspection,warmupVersion,draftBFrames;int[] supportedBFrames=[0];
    readonly CheckBox hdr=new(){AutoSize=true};
    internal bool HdrValue;
    internal readonly HdrConversionEditor conversion;
    internal readonly HdrOutputEditor hdrOutput;
    internal readonly Button Reset=new(){AutoSize=true};readonly Button apply=new(){AutoSize=true,MinimumSize=new Size(130,34)};
    readonly Label status=new(){AutoSize=true,MaximumSize=new Size(555,0)};
    string draft,draftChroma,autoText;int draftDepth;bool syncing,validating;int inspection;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]internal string Value{get;private set;}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]internal string ChromaValue{get;private set;}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]internal int BitDepthValue{get;private set;}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]internal int BFramesValue{get;private set;}
    internal H265AdvancedForm(Settings settings)
    {
        config=settings.Snapshot();draftHdrChroma=HdrChromaOptions.Stored(config);HdrValue=config.H265Hdr;hdr.Checked=HdrValue;BFramesValue=draftBFrames=H265BFrames.Normalize(config.H265BFrames);draftChroma=ChromaValue=H265AdvancedOptions.NormalizeChroma(config.H265Chroma);draftDepth=BitDepthValue=config.H265BitDepth==10?10:8;draft=Value=H265AdvancedOptions.Normalize(config.H265Profile);autoText=L.T("advanced.autoChecking");
        string mode=config.EncodingMode=="Automatic"?L.T("ui.000"):config.DirectEncoder=="CPU"?"CPU(SW)":config.DirectEncoder+" (HW)";
        Text=L.T("advanced.title","H265",mode);Font=new Font("맑은 고딕",11);StartPosition=FormStartPosition.CenterParent;ClientSize=new(600,Math.Min(710,Math.Max(420,Screen.FromPoint(Cursor.Position).WorkingArea.Height-50)));MinimumSize=Size;MaximumSize=Size;MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;
        var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(16),AutoScroll=true};Controls.Add(body);
        string encoder=H265AdvancedOptions.Encoder(config);string name=encoder switch{"libx265"=>"x265 (libx265)","libkvazaar"=>"Kvazaar (libkvazaar)","hevc_amf"=>"AMD AMF (hevc_amf)","hevc_nvenc"=>"NVIDIA NVENC (hevc_nvenc)","hevc_qsv"=>"Intel QSV (hevc_qsv)",_=>"Windows / Media Foundation (hevc_mf)"};
        if(config.EncodingMode=="Automatic"&&config.KeyframeInterval>0)name+=H265SoftwareOptions.Normalize(config.H265SoftwareEncoder)=="x265"?" → x265 (libx265)":" → Kvazaar (libkvazaar)";
        body.Controls.Add(AdvancedEncodingHeader.Create(L.T("advanced.encoder",name),Reset));
        speed=new EncodingSpeedEditor(config,help);body.Controls.Add(speed);
        void Row(string title,string topic,Control input){var row=new FlowLayoutPanel{Width=555,Height=43,WrapContents=false,Margin=Padding.Empty};row.Controls.Add(new Label{Text=L.T(title),Width=160,Height=32,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty});row.Controls.Add(input);help.Add(row,topic,L.T(title),L.T(topic+".summary"));body.Controls.Add(row);}
        chroma.Items.AddRange(["4:2:0","4:2:2","4:4:4"]);depth.Items.AddRange(["8 bit (SDR)","10 bit (SDR)"]);
        if(gpuFormatProbe)((AppComboBox)chroma).ItemEnabled=item=>
        {
            string format=((string)item).Replace(":","");
            if(HdrRecordingOptions.Enabled(Draft()))return HdrChromaOptions.Choices(Draft()).Contains(format);
            return format=="420"||!gpuFormatsReady||gpuFormats.Any(f=>f.Chroma==format);
        };
        Row("advanced.profile","hevc_profile",profile);Row("advanced.chroma","hevc_chroma",chroma);Row("advanced.depth","hevc_depth",depth);Row("advanced.bframes","hevc_bframes",bframes);
        body.Controls.Add(bframesStatus);
        hdr.Text=L.T("hdr.output.enable");Row("hdr.label","hdr_recording",hdr);
        hdrOutput=new HdrOutputEditor(config);
        body.Controls.Add(hdrOutput.Format);body.Controls.Add(hdrOutput.Plus);
        conversion=new HdrConversionEditor(config,help);
        hdrOutput.Changed+=RefreshView;
        hdr.CheckedChanged+=(_,_)=>{if(syncing)return;inspection++;bframesInspection++;warmupVersion++;RefreshView();if(!HdrRecordingOptions.Enabled(Draft()))_=InitializeInspectionAsync();};
        body.Controls.Add(status);body.Controls.Add(hdrOutput.Timing);body.Controls.Add(conversion);
        profile.SelectedIndexChanged+=async(_,_)=>{if(syncing||!profile.Enabled)return;draft=((Choice)profile.SelectedItem!).Id;await RefreshBFramesAsync();};
        chroma.SelectedIndexChanged+=async(_,_)=>{if(syncing||!chroma.Enabled)return;if(HdrRecordingOptions.Enabled(Draft())){draftHdrChroma=chroma.SelectedIndex switch{1=>"422",2=>"444",_=>"420"};RefreshView();return;}draftChroma=chroma.SelectedIndex switch{1=>"422",2=>"444",_=>"420"};if(gpuFormatProbe&&!gpuFormats.Contains((draftChroma,draftDepth)))draftDepth=draftDepth==8?10:8;RefreshView();await RefreshBFramesAsync();await RefreshAutoAsync();};
        depth.SelectedIndexChanged+=async(_,_)=>{if(syncing||!depth.Enabled)return;draftDepth=depth.SelectedIndex==1?10:8;RefreshView();await RefreshBFramesAsync();await RefreshAutoAsync();};
        bframes.SelectedIndexChanged+=async(_,_)=>{if(syncing||!bframes.Enabled||bframes.SelectedItem is not int value)return;draftBFrames=value;RefreshView();await RefreshAutoAsync();};
        speed.Changed+=async()=>{if(validating)return;await RefreshBFramesAsync();await RefreshAutoAsync();};
        Reset.Click+=async(_,_)=>{hdr.Checked=false;hdrOutput.Reset();conversion.ResetChoice();draft="Auto";draftChroma="420";draftHdrChroma="420";draftDepth=8;draftBFrames=0;speed.ResetChoice();status.Text="";await InitializeInspectionAsync();};
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=52,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(12,5,12,5)};var cancel=new Button{Text=L.T("settings.cancel"),DialogResult=DialogResult.Cancel,AutoSize=true,MinimumSize=new Size(100,34)};
        apply.Text=L.T("advanced.apply");apply.Click+=async(_,_)=>await ApplyAsync();footer.Controls.Add(cancel);footer.Controls.Add(new Panel{Width=90,Height=1});footer.Controls.Add(apply);Controls.Add(footer);AcceptButton=apply;CancelButton=cancel;
        AdvancedComboItems.RefreshAfterClose(this,RefreshView,profile,chroma,depth,bframes,speed.Choice);
        if(gpuFormatProbe&&!HdrRecordingOptions.Enabled(Draft()))_=InspectGpuFormats(cachedOnly:true);
        _=RefreshBFramesAsync(cachedOnly:true);
        _=RefreshAutoAsync(cachedOnly:true);
        RefreshView();
        Shown+=async(_,_)=>await InitializeInspectionAsync();FormClosed+=(_,_)=>{inspection++;bframesInspection++;warmupVersion++;};
        var theme=new ThemeStyler(this);theme.ApplySettingsDefaults();Disposed+=(_,_)=>help.Dispose();
    }
    internal Settings Draft(){var s=config.Snapshot();s.H265HdrChroma=draftHdrChroma;s.HdrConversionGpu=conversion.Value;s.H265Profile=draft;s.H265Chroma=draftChroma;s.H265BitDepth=draftDepth;s.H265BFrames=draftBFrames;s.H265Hdr=hdr.Checked;hdrOutput.ApplyFormat(s);return s;}
    void RefreshView()
    {
        if(profile.DroppedDown||chroma.DroppedDown||depth.DroppedDown||bframes.DroppedDown||speed.Choice.DroppedDown)return;
        syncing=true;try
        {
            var s=Draft();
            hdrOutput.Refresh(s,validating);
            conversion.RefreshState(HdrRecordingOptions.Enabled(s),validating);
            speed.SetBusy(validating);string formatName=HdrOutputOptions.FormatName(s);string depthLabel=HdrRecordingOptions.Enabled(s)?$"10 bit ({formatName})":"10 bit (SDR)";
            if(!Equals(depth.Items[1],depthLabel))depth.Items[1]=depthLabel;
            hdr.Enabled=!validating&&HdrRecordingOptions.Supported(s);
            if(HdrRecordingOptions.Enabled(s))
            {
                AdvancedComboItems.Update(profile,[new Choice("Main10",$"{(HdrChromaOptions.Effective(s)=="420"?"Main10":"Range Extensions")} ({formatName})")],0);
                chroma.SelectedIndex=HdrChromaOptions.Index(HdrChromaOptions.Effective(s));depth.SelectedIndex=1;
                bool supported=H265BFrames.HdrCanChange(s);
                AdvancedComboItems.Update(bframes,supported?[0,1,2,3]:[0],supported?H265BFrames.Value(s):0);
                profile.Enabled=depth.Enabled=false;chroma.Enabled=!validating&&HdrChromaOptions.Choices(s).Length>1;
                bframes.Enabled=supported&&!validating;Reset.Enabled=!validating;
                bframesStatus.Text=L.T("hdr.fixed").Replace("HDR10",formatName).Replace("Main10",HdrChromaOptions.Effective(s)=="420"?"Main10":"Range Extensions").Replace("4:2:0",HdrChromaOptions.Label(HdrChromaOptions.Effective(s)));
                return;
            }
            bool forced=H265AdvancedOptions.ForcedProfile(s),enabled=H265AdvancedOptions.CanChangeFormat(s);
            Choice[] profiles=[new("Auto",autoText),new("Main","Main")];
            if(forced){string effective=H265AdvancedOptions.EffectiveProfile(s);profiles=[..profiles,new(effective,H265AdvancedOptions.ProfileDisplay(effective))];}AdvancedComboItems.Update(profile,profiles,forced?2:draft=="Main"?1:0);
            profile.Enabled=!validating&&!forced;Reset.Enabled=!validating;
            chroma.SelectedIndex=H265AdvancedOptions.EffectiveChroma(s) switch{"422"=>1,"444"=>2,_=>0};depth.SelectedIndex=H265AdvancedOptions.EffectiveDepth(s)==10?1:0;
            chroma.Enabled=!validating&&enabled&&(config.DirectEncoder!="NVIDIA"||gpuFormatsReady&&gpuFormats.Any(f=>f.Chroma!="420"));
            depth.Enabled=!validating&&H265AdvancedOptions.CanChangeDepth(s)&&(!gpuFormatProbe||gpuFormatsReady&&gpuFormats.Contains((H265AdvancedOptions.EffectiveChroma(s),8))&&gpuFormats.Contains((H265AdvancedOptions.EffectiveChroma(s),10)));
            bool change=H265BFrames.CanChange(s);
            if(s.EncodingMode=="Automatic"&&s.KeyframeInterval==0){AdvancedComboItems.Update(bframes,[L.T("advanced.automatic")],0);}
            else{int[] values=change?(bframesReady?supportedBFrames:[0,1,2,3]):[0];int effective=H265BFrames.Value(s);AdvancedComboItems.Update(bframes,values.Cast<object>().ToArray(),Math.Max(0,Array.IndexOf(values,effective)));}
            bframes.Enabled=!validating&&change&&bframesReady&&supportedBFrames.Length>1;
            bframesStatus.Text=L.T(!change?"hevc.bframesUnsupported":!bframesReady?"advanced.bframesChecking":supportedBFrames.Length==1?"advanced.bframesUnavailable":"advanced.bframesSupported");
        }finally{syncing=false;}
    }
    // Avoid writing a failed capability check back into the user's B-frame draft.
    async Task<bool> CanInspectSoftwareAsync()
    {
        var s=Draft();
        if(!X265Availability.Needed(s))return true;
        var flags=await X265Availability.ForRecording(s);
        if(IsDisposed||Disposing||!Visible)return false;
        if(X265Availability.Available(flags,s.H265SoftwareEncoder))return true;
        autoText=L.T("advanced.autoUnknown");
        bframesReady=false;
        RefreshView();
        bframesStatus.Text=L.T(flags is null?"ffsetup.invalid":s.H265SoftwareEncoder=="Kvazaar"?"h265sw.kvazaarUnavailable":"h265sw.unavailable");
        return false;
    }
    async Task InitializeInspectionAsync()
    {
        if(HdrRecordingOptions.Enabled(Draft()))return;
        if(!await CanInspectSoftwareAsync())return;
        if(gpuFormatProbe&&!gpuFormatsReady)await InspectGpuFormats();
        if(IsDisposed||Disposing||!Visible||HdrRecordingOptions.Enabled(Draft()))return;
        WarmupTask=WarmFormatsAsync();var pending=RefreshBFramesAsync();await RefreshAutoAsync();await pending;
    }
    async Task InspectGpuFormats(bool cachedOnly=false)
    {
        var formats=new HashSet<(string Chroma,int Depth)>{("420",8)};
        foreach(var probe in AdvancedOptionWarmup.HevcFormats(Draft()))
        {
            if(IsDisposed||Disposing||(!cachedOnly&&!Visible))return;
            try
            {
                var task=cachedOnly?H265Inspection.Completed(probe):H265Inspection.Inspect(probe);
                if(task is null)return;
                await task;
                formats.Add((probe.H265Chroma,probe.H265BitDepth));
            }
            catch(Exception error){System.Diagnostics.Debug.WriteLine(error);}
        }
        if(IsDisposed||Disposing||(!cachedOnly&&!Visible))return;
        gpuFormats.UnionWith(formats);
        if(!gpuFormats.Contains((H265AdvancedOptions.EffectiveChroma(Draft()),draftDepth)))
        {
            if(gpuFormats.Contains((H265AdvancedOptions.EffectiveChroma(Draft()),8)))draftDepth=8;
            else if(gpuFormats.Contains((H265AdvancedOptions.EffectiveChroma(Draft()),10)))draftDepth=10;
            else{draftChroma="420";draftHdrChroma="420";draftDepth=8;}
        }
        gpuFormatsReady=true;
        chroma.Invalidate();
        RefreshView();
    }
    async Task WarmFormatsAsync()
    {
        if(HdrRecordingOptions.Enabled(Draft()))return;
        int version=++warmupVersion;var initial=Draft();if(!H265BFrames.Candidate(initial))return;
        var formats=new List<(string Chroma,int Depth)>{(H265AdvancedOptions.EffectiveChroma(initial),H265AdvancedOptions.EffectiveDepth(initial))};
        if(gpuFormatProbe)formats.AddRange(gpuFormats);
        else if(H265AdvancedOptions.CanChangeFormat(initial))foreach(string c in new[]{"420","422","444"})foreach(int d in new[]{8,10})formats.Add((c,d));
        foreach(var format in formats.Distinct())
        {
            if(IsDisposed||Disposing||!Visible||version!=warmupVersion)return;var s=initial.Snapshot();s.H265Chroma=format.Chroma;s.H265BitDepth=format.Depth;
            try{await H265BFrames.Supported(s);}catch(Exception error){System.Diagnostics.Debug.WriteLine(error);}
        }
    }
    async Task RefreshBFramesAsync(bool cachedOnly=false)
    {
        if(HdrRecordingOptions.Enabled(Draft()))return;
        int version=++bframesInspection;var snapshot=Draft();
        if(cachedOnly && X265Availability.Needed(snapshot))return;
        if(!cachedOnly&&(!await CanInspectSoftwareAsync()||version!=bframesInspection))return;
        if(H265BFrames.TryGetSupported(snapshot,out var cached)){supportedBFrames=cached;bframesReady=true;if(H265BFrames.CanChange(snapshot)&&!cached.Contains(H265BFrames.Value(snapshot)))draftBFrames=0;RefreshView();return;}
        if(cachedOnly)return;
        bframesReady=false;RefreshView();int[] values;
        try{values=await H265BFrames.Supported(snapshot);}catch(Exception error){values=[0];if(!IsDisposed)bframesStatus.AccessibleDescription=error.Message;}
        if(IsDisposed||Disposing||!Visible||version!=bframesInspection||validating)return;
        supportedBFrames=values;bframesReady=true;if(H265BFrames.CanChange(snapshot)&&!values.Contains(H265BFrames.Value(snapshot)))draftBFrames=0;RefreshView();
    }
    async Task RefreshAutoAsync(bool cachedOnly=false)
    {
        if(HdrRecordingOptions.Enabled(Draft()))return;
        int version=++inspection;RefreshView();
        try
        {
            if(!cachedOnly&&(!await CanInspectSoftwareAsync()||version!=inspection))return;
            var s=Draft();s.H265Profile="Auto";
            var task=cachedOnly?H265Inspection.Completed(s):H265Inspection.Inspect(s);
            if(task is null)return;
            var result=await task;if(IsDisposed||Disposing||(!cachedOnly&&!Visible)||version!=inspection)return;
            autoText=L.T("advanced.autoCurrent",result.Profile);
        }
        catch(Exception error){if(IsDisposed||Disposing||(!cachedOnly&&!Visible)||version!=inspection)return;autoText=L.T("advanced.autoUnknown");profile.AccessibleDescription=error.Message;}
        RefreshView();
    }
    async Task ApplyAsync()
    {
        if(AdvancedRecordingDraft.TryAcceptRecording(this))return;
        if(validating)return;
        if(!await CanInspectSoftwareAsync() || validating || IsDisposed || Disposing || !Visible)return;
        var s=AdvancedRecordingDraft.ReadCurrent(this);HdrValue=hdr.Checked;
        if(HdrRecordingOptions.Enabled(Draft())){try{HdrRecordingOptions.Validate(s);if(s.DirectEncoder=="NVIDIA"){validating=true;apply.Enabled=false;status.Text=L.T("advanced.checking");RefreshView();await HdrNvidiaOptions.Check(s);if(IsDisposed||Disposing||!Visible)return;}Value=draft;ChromaValue=draftChroma;BitDepthValue=draftDepth;BFramesValue=draftBFrames;AdvancedRecordingDraft.AcceptValidated(this,s);DialogResult=DialogResult.OK;}catch(Exception error){if(!IsDisposed&&!Disposing&&Visible){status.Text=L.T("advanced.failed");HelpService.ShowText(this,L.T("hdr.label"),error.Message);}}finally{if(!IsDisposed&&!Disposing){validating=false;apply.Enabled=true;RefreshView();}}return;}if(!H265AdvancedOptions.Explicit(s)&&!speed.Modified){Value=s.H265Profile;ChromaValue=s.H265Chroma;BitDepthValue=s.H265BitDepth;BFramesValue=s.H265BFrames;AdvancedRecordingDraft.AcceptValidated(this,s);DialogResult=DialogResult.OK;return;}
        bframesInspection++;validating=true;apply.Enabled=false;RefreshView();status.Text=L.T("advanced.checking");
        try{if(s.EncodingMode=="Automatic")await AutomaticOverlayEncoding.Resolve(s);else await EncoderPreflight.Shared.Resolve(s);if(IsDisposed||Disposing||!Visible)return;Value=s.H265Profile;ChromaValue=s.H265Chroma;BitDepthValue=s.H265BitDepth;BFramesValue=s.H265BFrames;AdvancedRecordingDraft.AcceptValidated(this,s);DialogResult=DialogResult.OK;}
        catch(Exception error){if(!IsDisposed&&!Disposing&&Visible){status.Text=L.T("advanced.failed");HelpService.ShowText(this,L.T("advanced.profile"),error.Message);}}
        finally{if(!IsDisposed&&!Disposing){validating=false;apply.Enabled=true;RefreshView();if(Visible&&!bframesReady)await RefreshBFramesAsync();}}
    }
    sealed record Choice(string Id,string Display){public override string ToString()=>Display;}
}
