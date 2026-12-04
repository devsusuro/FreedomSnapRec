namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    void AddArrowTiming(FlowLayoutPanel panel,LiveNumericUpDown initial,LiveNumericUpDown repeat,int initialValue,int repeatValue,string titleKey)
    {
        initial.Value=initialValue;repeat.Value=repeatValue;
        panel.Controls.Add(new Label{Text=L.T(titleKey),AutoSize=true,MaximumSize=new Size(570,0),Font=new Font(Font,FontStyle.Bold),Margin=new Padding(3,18,3,5)});
        foreach(var entry in new[]{(initial,"arrows.initial"),(repeat,"arrows.repeat")})
        {
            var row=new FlowLayoutPanel{AutoSize=true,MaximumSize=new Size(590,0),WrapContents=true};
            row.Controls.Add(new Label{Text=L.T(entry.Item2),Width=230,Height=32,TextAlign=ContentAlignment.MiddleLeft});row.Controls.Add(entry.Item1);
            row.Controls.Add(new Label{Text="ms",AutoSize=true,Margin=new Padding(3,8,3,0)});help.Add(row,"arrow_timing",L.T(titleKey),L.T("arrows.summary"));panel.Controls.Add(row);
        }
    }
}
