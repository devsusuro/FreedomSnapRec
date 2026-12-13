namespace FreedomSnapRec;
public sealed partial class MainForm
{
    DelayedControlHint? adjustmentHints;
    string AdjustmentStepText(NumericUpDown number,decimal step)
    {
        string value=step.ToString("0.###",System.Globalization.CultureInfo.CurrentCulture);
        bool english=settings.Language=="en-US";
        if(ReferenceEquals(number,inputs.GetValueOrDefault("Fps")))return value+" FPS";
        bool seconds=((ComboBox)inputs["KeyframeUnit"]).SelectedIndex==0;
        return value+(english?(seconds?" s":" frames"):(seconds?"초":"프레임"));
    }
    void AttachAdjustmentHint(Control control,Func<string> text)
    {
        if(adjustmentHints is null){adjustmentHints=new();Disposed+=(_,_)=>adjustmentHints.Dispose();}
        adjustmentHints.Attach(control,text);
    }
    void AttachSmallAdjustmentHint(NumericUpDown number)
    {
        foreach(Control child in number.Controls)
            if(child is not System.Windows.Forms.TextBox)AttachAdjustmentHint(child,()=>L.T("steps.smallHint",AdjustmentStepText(number,number.Increment)));
    }
    void ApplyMainAdjustmentOptions(){if(inputs.TryGetValue("Fps",out var fps))((NumericUpDown)fps).Increment=settings.FpsSmallStep;if(inputs.TryGetValue("KeyframeUnit",out var unit))SetKeyframeNumberFormat(((ComboBox)unit).SelectedIndex==0);}
    FlowLayoutPanel NumericSteps(string name,NumericUpDown number,Func<decimal> step)
    {
        var group=new FlowLayoutPanel{Name=name,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=Padding.Empty,Padding=Padding.Empty};
        foreach(var (text,direction,key) in new[]{("▲",1,"nudge.increase"),("▼",-1,"nudge.decrease")})
        {
            var button=new Button{Name=name+(direction>0?"Up":"Down"),Text=text,Width=18,Height=number.Height,Margin=new Padding(0,0,1,0),Padding=Padding.Empty,FlatStyle=FlatStyle.Flat,Font=new Font(Font.FontFamily,9),Enabled=number.Enabled,TextAlign=ContentAlignment.MiddleCenter};button.FlatAppearance.BorderSize=1;
            button.Click+=(_,_)=>number.Value=Math.Clamp(number.Value+direction*step(),number.Minimum,number.Maximum);
            button.AccessibleName=L.T(key,step());AttachAdjustmentHint(button,()=>L.T(key,AdjustmentStepText(number,step())));
            number.EnabledChanged+=(_,_)=>button.Enabled=number.Enabled;number.SizeChanged+=(_,_)=>button.Height=number.Height;
            group.Controls.Add(button);
        }
        return group;
    }
}
