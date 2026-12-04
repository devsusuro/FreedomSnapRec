namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly RadioButton svtAv1=new(){Appearance=Appearance.Button,AutoSize=true,Text="SVT-AV1"};
    readonly RadioButton aomAv1=new(){Appearance=Appearance.Button,AutoSize=true,Text="libaom-av1"};
    readonly RadioButton rav1eAv1=new(){Appearance=Appearance.Button,AutoSize=true,Text="rav1e"};
    FlowLayoutPanel? av1SoftwareRow;Panel? softwareChoiceSlot;
    string SelectedAv1Software=>aomAv1.Checked?"libaom-av1":rav1eAv1.Checked?"rav1e":"SVT-AV1";
    void InitializeAv1SoftwareChoice()
    {
        av1SoftwareRow=Row(L.T("av1sw.label"));av1SoftwareRow.Controls.OfType<Label>().First().Width=170+TextRenderer.MeasureText("가",Font,Size.Empty,TextFormatFlags.NoPadding).Width;
        string selected=Av1SoftwareOptions.Normalize(settings.Av1SoftwareEncoder);svtAv1.Checked=selected=="SVT-AV1";aomAv1.Checked=selected=="libaom-av1";rav1eAv1.Checked=selected=="rav1e";
        var margin=rav1eAv1.Margin;
        rav1eAv1.Margin=new Padding(margin.Left+16,margin.Top,margin.Right,margin.Bottom);
        av1SoftwareRow.Controls.AddRange([svtAv1,aomAv1,rav1eAv1]);inputs["Av1SoftwareSvt"]=svtAv1;inputs["Av1SoftwareAom"]=aomAv1;inputs["Av1SoftwareRav1e"]=rav1eAv1;
        help.Add(av1SoftwareRow,"av1_software",L.T("av1sw.label"),L.T("av1sw.summary"));
        foreach(var choice in new[]{svtAv1,aomAv1,rav1eAv1})choice.CheckedChanged+=(_,_)=>UpdateEncoderChoice();
    }
    void RefreshAv1SoftwareChoice(bool idle,bool video,string encoder)
    {
        if(av1SoftwareRow is null)return;av1SoftwareRow.Visible=video&&S("Codec")=="AV1";
        var label=av1SoftwareRow.Controls.OfType<Label>().First();label.Text="└ "+L.T("av1sw.label");
        svtAv1.Enabled=aomAv1.Enabled=rav1eAv1.Enabled=idle&&video&&S("Codec")=="AV1"&&(direct.Checked&&encoder=="CPU"||automatic.Checked);
    }
    void InitializeSoftwareChoiceSlot()
    {
        var rows=new[]{h264SoftwareRow!,h265SoftwareRow!,av1SoftwareRow!};int index=panel.Controls.GetChildIndex(rows[0]);
        softwareChoiceSlot=new Panel{Name="softwareChoiceSlot",Width=570,Height=38,Margin=rows[0].Margin};
        foreach(var row in rows){panel.Controls.Remove(row);row.AutoSize=false;row.MinimumSize=Size.Empty;row.MaximumSize=Size.Empty;row.WrapContents=false;row.Dock=DockStyle.Fill;row.Margin=Padding.Empty;softwareChoiceSlot.Controls.Add(row);}
        void Fit(){softwareChoiceSlot.Height=Math.Max(38,rows.SelectMany(r=>r.Controls.Cast<Control>()).Max(c=>c.Height+c.Margin.Vertical));}
        foreach(var control in rows.SelectMany(r=>r.Controls.Cast<Control>()))control.FontChanged+=(_,_)=>Fit();Fit();panel.Controls.Add(softwareChoiceSlot);panel.Controls.SetChildIndex(softwareChoiceSlot,index);
    }
    bool Av1AmdSelected=>direct.Checked&&inputs.TryGetValue("DirectEncoder",out var control)&&((ComboBox)control).SelectedItem is EncoderChoice choice&&choice.Id=="AMD";
    (bool Amd,string Language)? codecLabelState;
    void RefreshCodecItemLabels()
    {
        var state=(Av1AmdSelected,L.Language);if(codecLabelState==state)return;codecLabelState=state;
        ((AppComboBox)inputs["Codec"]).RefreshItemLabels();
    }
}
