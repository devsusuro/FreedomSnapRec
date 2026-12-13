namespace FreedomSnapRec;
internal sealed class AdditionalSoftwareForm:Form
{
    readonly Settings config;readonly HelpService help=new();readonly bool vp9;
    internal Settings Result;
    internal readonly HdrConversionEditor? conversion;
    readonly HdrOutputEditor? hdrOutput;
    internal readonly ComboBox choice=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    internal readonly LiveNumericUpDown number=new(){Width=90,Minimum=0};
    internal readonly ComboBox tileColumns=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285},tileRows=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    internal readonly LiveNumericUpDown lookahead=new(){Width=90,Minimum=0,Maximum=25};
    internal readonly CheckBox rowMt=new(){AutoSize=true};
    internal readonly CheckBox hdr=new(){AutoSize=true};
    readonly ComboBox hdrChroma=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};Control? hdrChromaRow;
    readonly Label phase=new(){AutoSize=true,MaximumSize=new Size(555,0),Margin=new Padding(0,6,0,8)};
    internal readonly Button Reset=new(){AutoSize=true};readonly Button apply=new(){AutoSize=true,MinimumSize=new Size(130,34)};
    readonly Label status=new(){AutoSize=true,MaximumSize=new Size(555,0)};bool validating;
    internal AdditionalSoftwareForm(Settings settings)
    {
        config=settings.Snapshot();Result=config.Snapshot();vp9=config.Codec=="VP9";Text=L.T("advanced.title",vp9?"VP9":"Ut Video","CPU(SW)");Font=new Font("맑은 고딕",11);StartPosition=FormStartPosition.CenterParent;ClientSize=new(600,vp9?Math.Min(730,Math.Max(480,Screen.FromPoint(Cursor.Position).WorkingArea.Height-50)):448);MinimumSize=Size;MaximumSize=Size;MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;
        var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(16),AutoScroll=true};Controls.Add(body);body.Controls.Add(AdvancedEncodingHeader.Create(L.T("advanced.encoder",vp9?"libvpx-vp9":"FFmpeg Ut Video (utvideo)"),Reset));
        void Row(string title,string topic,Control input){var row=new FlowLayoutPanel{Width=555,Height=43,WrapContents=false,Margin=Padding.Empty};row.Controls.Add(new Label{Text=L.T(title),Width=160,Height=32,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty});row.Controls.Add(input);help.Add(row,topic,L.T(title),L.T(topic+".summary"));body.Controls.Add(row);}
        if(vp9)
        {
            choice.Items.AddRange([new Item("realtime",L.T("vp9.realtime")),new Item("good",L.T("vp9.good"))]);choice.SelectedIndex=Vp9Options.Deadline(config.Vp9Deadline)=="good"?1:0;number.Maximum=choice.SelectedIndex==1?5:8;number.Value=Math.Min(Vp9Options.Speed(config.Vp9Speed),number.Maximum);rowMt.Text=L.T("ffv1.enabled");rowMt.Checked=config.Vp9RowMt;
            choice.SelectedIndexChanged+=(_,_)=>{number.Maximum=choice.SelectedIndex==1?5:8;lookahead.Enabled=!validating&&choice.SelectedIndex==1;};
            Row("vp9.deadline","vp9_mode",choice);Row("advanced.speed","vp9_speed",number);Row("vp9.rowMt","vp9_threads",rowMt);
            tileColumns.Items.Add(L.T("tiles.auto"));tileRows.Items.Add(L.T("tiles.auto"));for(int i=0;i<=6;i++)tileColumns.Items.Add((1<<i).ToString());for(int i=0;i<=2;i++)tileRows.Items.Add((1<<i).ToString());
            tileColumns.SelectedIndex=Math.Clamp(config.Vp9TileColumns,-1,6)+1;tileRows.SelectedIndex=Math.Clamp(config.Vp9TileRows,-1,2)+1;lookahead.Value=Math.Clamp(config.Vp9Lookahead,0,25);lookahead.Enabled=choice.SelectedIndex==1;
            Row("tiles.columns","vp9_tiles",tileColumns);Row("tiles.rows","vp9_tiles",tileRows);Row("vp9.lookahead","vp9_lookahead",lookahead);
            hdr.Text=L.T("vp9.hdrExperimental");hdr.Checked=config.Vp9Hdr;hdr.Enabled=HdrVp9Options.Available(config)||hdr.Checked;
            hdrChroma.Items.AddRange(["4:2:0","4:2:2","4:4:4"]);hdrChroma.SelectedIndex=HdrChromaOptions.Index(HdrChromaOptions.Stored(config));
            Row("hdr.label","vp9_hdr",hdr);Row("advanced.chroma","hdr_recording",hdrChroma);hdrChromaRow=hdrChroma.Parent;hdrOutput=new(config);hdrOutput.AddFormatRows(body);hdrOutput.Changed+=RefreshPhase;conversion=new HdrConversionEditor(config,help);hdr.CheckedChanged+=(_,_)=>{RefreshPhase();hdr.Enabled=!validating&&(HdrVp9Options.Available(config)||hdr.Checked);};
        }
        else
        {
            choice.Items.AddRange([new Item("left",L.T("utvideo.left")),new Item("median",L.T("utvideo.median")),new Item("none",L.T("utvideo.none"))]);choice.SelectedIndex=UtVideoOptions.Predictor(config.UtVideoPredictor) switch{"median"=>1,"none"=>2,_=>0};number.Maximum=Math.Min(256,RecordingPadding.EncodedSize(config.Area.Size).Height);number.Value=Math.Min(UtVideoOptions.Slices(config.UtVideoSlices),number.Maximum);
            Row("utvideo.predictor","utvideo_prediction",choice);Row("ffv1.slices","utvideo_slices",number);
        }
        RefreshPhase();body.Controls.Add(phase);body.Controls.Add(status);if(conversion is not null)body.Controls.Add(conversion);
        Reset.Click+=(_,_)=>{if(validating)return;choice.SelectedIndex=0;number.Value=vp9?6:0;rowMt.Checked=true;if(vp9){hdrChroma.SelectedIndex=0;tileColumns.SelectedIndex=tileRows.SelectedIndex=0;lookahead.Value=0;hdr.Checked=false;hdrOutput?.Reset();conversion?.ResetChoice();}status.Text="";};
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=52,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(12,5,12,5)};var cancel=new Button{Text=L.T("settings.cancel"),DialogResult=DialogResult.Cancel,AutoSize=true,MinimumSize=new Size(100,34)};apply.Text=L.T("advanced.apply");apply.Click+=async(_,_)=>await ApplyAsync();footer.Controls.Add(cancel);footer.Controls.Add(new Panel{Width=90,Height=1});footer.Controls.Add(apply);Controls.Add(footer);AcceptButton=apply;CancelButton=cancel;
        var theme=new ThemeStyler(this);theme.ApplySettingsDefaults();Disposed+=(_,_)=>help.Dispose();
    }
    void RefreshPhase(){if(hdrChromaRow is not null){hdrChromaRow.Visible=hdr.Checked;hdrChroma.Enabled=hdr.Checked&&!validating;}conversion?.RefreshState(hdr.Checked,validating);var draft=hdrOutput is null?null:Draft();if(draft is not null)hdrOutput!.Refresh(draft,validating);phase.Text=(vp9?L.T("vp9.tileLimit")+"\n":"")+L.T(vp9?(hdr.Checked?"vp9.hdrPhase":"vp9.phase"):"utvideo.phase",draft is not null&&HdrOutputOptions.Hlg(draft)?"HLG":"PQ").Replace("Profile 2",draft is not null&&HdrChromaOptions.Effective(draft)!="420"?"Profile 3":"Profile 2").Replace("4:2:0",draft is not null?HdrChromaOptions.Label(HdrChromaOptions.Effective(draft)):"4:2:0");}
    internal Settings Draft(){var s=config.Snapshot();if(vp9){s.HdrConversionGpu=conversion!.Value;s.Vp9Hdr=hdr.Checked;s.Vp9HdrChroma=hdrChroma.SelectedIndex switch{1=>"422",2=>"444",_=>"420"};s.Vp9Deadline=((Item)choice.SelectedItem!).Id;s.Vp9Speed=(int)number.Value;s.Vp9RowMt=rowMt.Checked;s.Vp9TileColumns=tileColumns.SelectedIndex-1;s.Vp9TileRows=tileRows.SelectedIndex-1;s.Vp9Lookahead=(int)lookahead.Value;hdrOutput!.ApplyFormat(s);}else{s.UtVideoPredictor=((Item)choice.SelectedItem!).Id;s.UtVideoSlices=(int)number.Value;}return s;}
    async Task ApplyAsync()
    {
        if(AdvancedRecordingDraft.TryAcceptRecording(this))return;
        if(validating)return;var s=AdvancedRecordingDraft.ReadCurrent(this);validating=true;apply.Enabled=Reset.Enabled=choice.Enabled=number.Enabled=rowMt.Enabled=tileColumns.Enabled=tileRows.Enabled=lookahead.Enabled=hdr.Enabled=false;RefreshPhase();status.Text=L.T("advanced.checking");
        try{if(vp9&&s.Vp9Hdr)await HdrVp9Probe.Check(s);else await EncoderPreflight.Shared.Resolve(s);if(IsDisposed||Disposing||!Visible)return;Result=s;AdvancedRecordingDraft.AcceptValidated(this,s);DialogResult=DialogResult.OK;}
        catch(Exception e){if(!IsDisposed&&!Disposing&&Visible){status.Text=L.T("advanced.failed");HelpService.ShowText(this,Text,e.Message);}}
        finally{if(!IsDisposed&&!Disposing){validating=false;apply.Enabled=Reset.Enabled=choice.Enabled=number.Enabled=rowMt.Enabled=tileColumns.Enabled=tileRows.Enabled=true;lookahead.Enabled=vp9&&choice.SelectedIndex==1;hdr.Enabled=vp9&&(HdrVp9Options.Available(config)||hdr.Checked);RefreshPhase();}}
    }
    sealed record Item(string Id,string Text){public override string ToString()=>Text;}
}
