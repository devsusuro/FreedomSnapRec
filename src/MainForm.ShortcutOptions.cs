namespace FreedomSnapRec;
public sealed partial class MainForm
{
    void InitializeGlobalShortcutOptions()
    {
        var row=new Panel{Name="globalShortcutOptions",Width=570,Height=52,Margin=new Padding(3)};
        var overlap=new CheckBox{Text=L.T("hotkeys.allowOverlap"),Checked=settings.AllowOverlappingHotkeys,AutoSize=false,Height=48,Top=2,TextAlign=ContentAlignment.MiddleLeft};
        var pass=new CheckBox{Text=L.T("hotkeys.passGlobal"),Checked=settings.PassGlobalHotkeys,AutoSize=false,Height=48,Top=2,TextAlign=ContentAlignment.MiddleLeft};
        inputs["AllowOverlappingHotkeys"]=overlap;inputs["PassGlobalHotkeys"]=pass;row.Controls.Add(overlap);row.Controls.Add(pass);panel.Controls.Add(row);
        void Arrange()
        {
            row.Width=Math.Max(570,panel.ClientSize.Width-panel.Padding.Horizontal-row.Margin.Horizontal);
            int middle=Math.Clamp(panel.ClientSize.Width/2-row.Left,6,row.Width-1);
            overlap.SetBounds(0,2,overlap.GetPreferredSize(Size.Empty).Width,48);pass.SetBounds(middle,2,pass.GetPreferredSize(Size.Empty).Width,48);
        }
        row.LocationChanged+=(_,_)=>Arrange();panel.SizeChanged+=(_,_)=>Arrange();Arrange();
        pass.CheckedChanged+=(_,_)=>{settings.PassGlobalHotkeys=pass.Checked;MarkSettingsChanged();RegisterKeys();};
    }
    void InitializeBoldCodecChoices()
    {
        foreach(string key in new[]{"Codec","DirectEncoder","AudioCodec"})
        {
            var font=new Font(inputs[key].Font,FontStyle.Bold);inputs[key].Font=font;Disposed+=(_,_)=>font.Dispose();
        }
    }
}
