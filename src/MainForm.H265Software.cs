namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly RadioButton x265H265=new(){Appearance=Appearance.Button,AutoSize=true,Text="x265"};
    readonly RadioButton kvazaarH265=new(){Appearance=Appearance.Button,AutoSize=true,Text="Kvazaar"};
    FlowLayoutPanel? h265SoftwareRow;
    string SelectedH265Software=>kvazaarH265.Checked?"Kvazaar":"x265";
    bool HevcHdrActive(string encoder)=>S("Codec")=="HEVC"&&settings.H265Hdr&&direct.Checked&&(encoder is "AMD" or "NVIDIA"||encoder=="CPU"&&SelectedH265Software=="x265");
    string HevcHdrSummary(string encoder)
    {
        string format=settings.H265Hlg?"HLG":settings.H265Hdr10Plus?"HDR10+":"";
        string name=format.Length==0?L.T("hdr.experimental"):$"{format} · {L.T("hdr.output.experimental")}";
        return name+" · Main10 / 4:2:0 / 10-bit";
    }
    void InitializeH265SoftwareChoice()
    {
        h265SoftwareRow=Row(L.T("h265sw.label"));h265SoftwareRow.Controls.OfType<Label>().First().Width=170+TextRenderer.MeasureText("가",Font,Size.Empty,TextFormatFlags.NoPadding).Width;
        x265H265.Checked=H265SoftwareOptions.Normalize(settings.H265SoftwareEncoder)=="x265";kvazaarH265.Checked=!x265H265.Checked;
        h265SoftwareRow.Controls.AddRange([x265H265,kvazaarH265]);inputs["H265SoftwareX265"]=x265H265;inputs["H265SoftwareKvazaar"]=kvazaarH265;
        help.Add(h265SoftwareRow,"h265_software",L.T("h265sw.label"),L.T("h265sw.summary"));
        x265H265.CheckedChanged+=(_,_)=>UpdateEncoderChoice();kvazaarH265.CheckedChanged+=(_,_)=>UpdateEncoderChoice();
    }
    void RefreshH265SoftwareChoice(bool idle,bool video,string encoder)
    {
        if(h265SoftwareRow is null)return;h265SoftwareRow.Visible=video&&S("Codec")=="HEVC";
        var label=h265SoftwareRow.Controls.OfType<Label>().First();label.Text="└ "+L.T("h265sw.label");label.Height=Math.Max(32,TextRenderer.MeasureText(label.Text,label.Font,new Size(label.Width,0),TextFormatFlags.WordBreak).Height+2);
        bool conversion=automatic.Checked&&inputs.ContainsKey("KeyframeInterval")&&((NumericUpDown)inputs["KeyframeInterval"]).Value>0;
        softwareHevcSelectable=idle&&video&&S("Codec")=="HEVC"&&(direct.Checked&&encoder=="CPU"||conversion);
        RefreshX265Availability();
    }
    long nextX265Check;
    bool softwareHevcSelectable;
    Task<X265Availability.Support?>? x265Probe;
    void RefreshX265Availability()
    {
        if(!softwareHevcSelectable){x265Probe=null;kvazaarH265.Enabled=x265H265.Enabled=false;return;}
        nextX265Check=Environment.TickCount64+2000;
        x265Probe=X265Availability.Inspect(settings);
        ApplyX265Availability(recheck:false);
    }
    void ApplyX265Availability(bool recheck=true)
    {
        if(x265Probe is not {IsCompleted:true}){kvazaarH265.Enabled=x265H265.Enabled=false;return;}
        // A tool update can complete while the previous encoder list is in flight.
        var current=recheck?X265Availability.Inspect(settings):x265Probe;
        if(!current.IsCompleted){x265Probe=current;kvazaarH265.Enabled=x265H265.Enabled=false;return;}
        var flags=current.IsCompletedSuccessfully?current.Result:null;
        x265H265.Text=flags?.X265==false?"x265 (N/A)":"x265";
        kvazaarH265.Text=flags?.Kvazaar==false?"Kvazaar (N/A)":"Kvazaar";
        x265H265.Enabled=softwareHevcSelectable && flags?.X265==true;
        kvazaarH265.Enabled=softwareHevcSelectable && flags?.Kvazaar==true;
        x265Probe=null;
    }
    void PollX265Availability()
    {
        if(!softwareHevcSelectable || TargetBusy)return;
        if(Environment.TickCount64>=nextX265Check)RefreshX265Availability();
        else if(x265Probe is {IsCompleted:true})ApplyX265Availability();
    }
}
