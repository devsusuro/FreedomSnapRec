namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly RadioButton windowsH264=new(){Appearance=Appearance.Button,AutoSize=true,Text="Windows SW(H264)"};
    readonly RadioButton x264H264=new(){Appearance=Appearance.Button,AutoSize=true,Text="x264"};
    string SelectedH264Software=>windowsH264.Checked?"Windows":"x264";
    FlowLayoutPanel? h264SoftwareRow;
    bool WindowsH264Selected=>settings.CaptureTarget is not ("Audio" or "Webcam")&&direct.Checked&&S("Codec")=="H264"&&((ComboBox)inputs["DirectEncoder"]).SelectedIndex==0&&windowsH264.Checked;
    void InitializeH264SoftwareChoice()
    {
        h264SoftwareRow=Row(L.T("h264sw.label"));h264SoftwareRow.Controls.OfType<Label>().First().Width=170+TextRenderer.MeasureText("가",Font,Size.Empty,TextFormatFlags.NoPadding).Width;windowsH264.Checked=settings.H264SoftwareEncoder=="Windows";x264H264.Checked=!windowsH264.Checked;
        h264SoftwareRow.Controls.Add(x264H264);h264SoftwareRow.Controls.Add(windowsH264);
        inputs["H264SoftwareWindows"]=windowsH264;inputs["H264SoftwareX264"]=x264H264;
        help.Add(h264SoftwareRow,"h264_software",L.T("h264sw.label"),L.T("h264sw.summary"));
        windowsH264.CheckedChanged+=(_,_)=>UpdateEncoderChoice();x264H264.CheckedChanged+=(_,_)=>UpdateEncoderChoice();
    }
    void RefreshH264SoftwareChoice(bool idle,bool video,string encoder)
    {
        if(h264SoftwareRow is null)return;
        h264SoftwareRow.Visible=video&&S("Codec")=="H264";
        var label=h264SoftwareRow.Controls.OfType<Label>().First();label.Text="└ "+L.T("h264sw.label");label.Height=Math.Max(32,TextRenderer.MeasureText(label.Text,label.Font,new Size(label.Width,0),TextFormatFlags.WordBreak).Height+2);
        bool needed=video&&S("Codec")=="H264"&&direct.Checked&&encoder=="CPU";
        windowsH264.Enabled=x264H264.Enabled=idle&&needed;
    }
}
