namespace FreedomSnapRec;
internal sealed class AreaResolutionForm:Form
{
    internal readonly NumericUpDown WidthValue=new(){Minimum=16,Maximum=16384,Width=105};
    internal readonly NumericUpDown HeightValue=new(){Minimum=16,Maximum=16384,Width=105};
    internal Size Result=>new((int)WidthValue.Value,(int)HeightValue.Value);
    internal AreaResolutionForm(Size current)
    {
        Text=L.T("presets.manual");AutoScaleMode=AutoScaleMode.None;Font=new Font("맑은 고딕",11,FontStyle.Regular,GraphicsUnit.Point);ClientSize=new Size(320,155);FormBorderStyle=FormBorderStyle.FixedDialog;MinimizeBox=false;MaximizeBox=false;ShowInTaskbar=false;StartPosition=FormStartPosition.CenterParent;
        var fields=new TableLayoutPanel{Dock=DockStyle.Top,Height=92,ColumnCount=3,RowCount=2,Padding=new Padding(12)};fields.ColumnStyles.Add(new(SizeType.Absolute,80));fields.ColumnStyles.Add(new(SizeType.Absolute,115));fields.ColumnStyles.Add(new(SizeType.Percent,100));
        WidthValue.Value=Math.Clamp(current.Width,16,16384);HeightValue.Value=Math.Clamp(current.Height,16,16384);
        fields.Controls.Add(new Label{Text=L.T("presets.width"),AutoSize=true},0,0);fields.Controls.Add(WidthValue,1,0);fields.Controls.Add(new Label{Text="px",AutoSize=true},2,0);
        fields.Controls.Add(new Label{Text=L.T("presets.height"),AutoSize=true},0,1);fields.Controls.Add(HeightValue,1,1);fields.Controls.Add(new Label{Text="px",AutoSize=true},2,1);
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=46,Padding=new Padding(12,4,12,4)};
        var apply=new Button{Text=L.T("presets.apply"),DialogResult=DialogResult.OK,Width=88,Height=28};var cancel=new Button{Text=L.T("settings.cancel"),DialogResult=DialogResult.Cancel,Width=88,Height=28,Margin=new Padding(43,3,3,3)};
        footer.Controls.Add(apply);footer.Controls.Add(cancel);Controls.Add(fields);Controls.Add(footer);AcceptButton=apply;CancelButton=cancel;NumericInputBehavior.Chain(WidthValue,HeightValue);Shown+=(_,_)=>{WidthValue.Focus();WidthValue.Select(0,WidthValue.Text.Length);};
    }
}
