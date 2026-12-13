namespace FreedomSnapRec;
internal sealed class DrawingNumberPreview(Func<DrawingNumbers> read):Control
{
    internal DrawingNumberPreview():this(()=>new()){}
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);for(int y=0;y<Height;y+=12)for(int x=0;x<Width;x+=12)e.Graphics.FillRectangle((x/12+y/12)%2==0?Brushes.White:Brushes.LightGray,x,y,12,12);
        var n=read();var state=e.Graphics.Save();float scale=Math.Min(1,(Math.Min(Width,Height)-12)/200f);e.Graphics.TranslateTransform(Width/2f,Height/2f);e.Graphics.ScaleTransform(scale,scale);
        var item=new DrawingItem(DrawingTool.Number,[PointF.Empty],new(Color.Black.ToArgb()),Number:1,NumberSize:n.Size,NumberFill:n.Fill,NumberText:n.Text,NumberBorder:n.Border,NumberBackgroundTransparency:n.BackgroundTransparency,NumberTextTransparency:n.TextTransparency,NumberBorderColor:n.BorderColor);
        DrawingGraphics.Paint(e.Graphics,item,new(1,1));e.Graphics.Restore(state);e.Graphics.DrawRectangle(Pens.Gray,0,0,Width-1,Height-1);
    }
}
