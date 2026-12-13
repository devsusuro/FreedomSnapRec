namespace FreedomSnapRec;
internal sealed class DrawingTextPreview:Control
{
    readonly Func<DrawingStyle> read;
    internal DrawingTextPreview(Func<DrawingStyle> read){this.read=read;SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint,true);}
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);for(int y=0;y<Height;y+=12)for(int x=0;x<Width;x+=12)e.Graphics.FillRectangle((x/12+y/12)%2==0?Brushes.White:Brushes.LightGray,x,y,12,12);
        var item=new DrawingItem(DrawingTool.Text,[PointF.Empty],read(),"Abc");using var region=DrawingGraphics.Shape(item,new(1,1));var box=region.GetBounds(e.Graphics);
        if(box.Width>0&&box.Height>0)
        {
            float scale=Math.Min(1,Math.Min((Width-16)/box.Width,(Height-16)/box.Height));var saved=e.Graphics.Save();e.Graphics.TranslateTransform(Width/2f,Height/2f);e.Graphics.ScaleTransform(scale,scale);e.Graphics.TranslateTransform(-box.Left-box.Width/2,-box.Top-box.Height/2);DrawingGraphics.Paint(e.Graphics,item,new(1,1));e.Graphics.Restore(saved);
        }
        e.Graphics.DrawRectangle(Pens.Gray,0,0,Width-1,Height-1);
    }
}
