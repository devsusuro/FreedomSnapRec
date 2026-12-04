namespace FreedomSnapRec;
internal static class AdvancedEncodingHeader
{
    internal static Panel Create(string text,Button reset)
    {
        var row=new Panel{Name="advancedHeader",Width=555,Height=46,Margin=Padding.Empty};
        var label=new Label{Name="advancedEncoderLabel",Text=text,AutoSize=true,MaximumSize=new Size(400,0),Location=Point.Empty};reset.Name="resetAdvanced";reset.Text=L.T("advanced.reset");reset.AutoSize=true;reset.Anchor=AnchorStyles.Top|AnchorStyles.Right;row.Controls.AddRange([label,reset]);
        bool arranging=false;void Arrange(){if(arranging)return;arranging=true;try{reset.Size=reset.PreferredSize;reset.Location=new(Math.Max(0,row.ClientSize.Width-reset.Width),0);label.MaximumSize=new Size(Math.Max(1,reset.Left-16),0);row.Height=Math.Max(label.Bottom,reset.Bottom)+12;}finally{arranging=false;}}
        row.Layout+=(_,_)=>Arrange();row.FontChanged+=(_,_)=>Arrange();Arrange();return row;
    }
}
