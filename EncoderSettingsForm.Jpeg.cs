namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    internal readonly CheckBox ScreenshotJpegli=new(){AutoSize=true};
    internal readonly ComboBox ScreenshotDct=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=270};
    internal readonly LiveNumericUpDown ScreenshotSmoothing=new(){Minimum=0,Maximum=100,Width=90};
    readonly List<Control> jpegRows=new();
    int preferredScreenshotDct;bool syncingJpegDct;
    void InitializeJpegOptions(Func<string,FlowLayoutPanel> row)
    {
        preferredScreenshotDct=settings.ScreenshotDct;
        ScreenshotJpegli.Text=L.T("jpeg.useJpegli");ScreenshotJpegli.Checked=settings.ScreenshotJpegli;
        var toggle=row("");
        var placeholder=toggle.Controls[0];
        toggle.Controls.Remove(placeholder);
        placeholder.Dispose();
        toggle.Controls.Add(ScreenshotJpegli);
        help.Add(toggle,"jpegli",ScreenshotJpegli.Text,"");
        jpegRows.Add(toggle);
        ScreenshotDct.Items.AddRange([L.T("jpeg.dctInteger"),L.T("jpeg.dctFast"),L.T("jpeg.dctFloat")]);
        ScreenshotDct.SelectedIndex=ScreenshotJpegli.Checked?2:preferredScreenshotDct;
        ScreenshotSmoothing.Value=settings.ScreenshotSmoothing;
        ScreenshotJpegli.CheckedChanged+=(_,_)=>RefreshJpegOptionRows();
        ScreenshotDct.SelectedIndexChanged+=(_,_)=>{if(!syncingJpegDct&&!ScreenshotJpegli.Checked&&ScreenshotDct.SelectedIndex>=0)preferredScreenshotDct=ScreenshotDct.SelectedIndex;};
    }
    void AddJpegAdvancedRows(Func<string,FlowLayoutPanel> row)
    {
        var dct=row(L.T("jpeg.dct"));dct.Controls.Add(ScreenshotDct);help.Add(dct,"jpeg-dct-help",L.T("jpeg.dct"),"");jpegRows.Add(dct);
        var smoothing=row(L.T("jpeg.smoothing"));smoothing.Controls.Add(ScreenshotSmoothing);help.Add(smoothing,"jpeg-smoothing-help",L.T("jpeg.smoothing"),"");jpegRows.Add(smoothing);
    }
    void RefreshJpegOptionRows()
    {
        if(ScreenshotDct.Items.Count==0)return;
        bool jpeg=ScreenshotFormat.SelectedItem?.ToString()=="JPG";
        foreach(var row in jpegRows){row.Margin=new Padding(17,row.Margin.Top,row.Margin.Right,row.Margin.Bottom);row.Visible=jpeg;}
        syncingJpegDct=true;try{ScreenshotDct.SelectedIndex=ScreenshotJpegli.Checked?2:preferredScreenshotDct;}finally{syncingJpegDct=false;}
        ScreenshotDct.Enabled=!ScreenshotJpegli.Checked;
    }
    void ReadJpegOptions(){settings.ScreenshotJpegli=ScreenshotJpegli.Checked;settings.ScreenshotDct=preferredScreenshotDct;settings.ScreenshotSmoothing=(int)ScreenshotSmoothing.Value;}
    void ResetJpegOptions(Settings defaults){preferredScreenshotDct=defaults.ScreenshotDct;ScreenshotSmoothing.Value=defaults.ScreenshotSmoothing;ScreenshotJpegli.Checked=defaults.ScreenshotJpegli;RefreshJpegOptionRows();}
}
