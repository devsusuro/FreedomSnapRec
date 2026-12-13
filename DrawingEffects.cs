using System.Drawing.Drawing2D;
namespace FreedomSnapRec;
internal static class DrawingEffects
{
    internal static bool SupportsDash(DrawingTool tool)=>tool is DrawingTool.Line or DrawingTool.Arrow or DrawingTool.Rectangle or DrawingTool.Ellipse;
    internal static Region CutRegion(DrawingCut cut,Size canvas)
    {
        var points=cut.Points.Select(p=>new PointF(p.X*canvas.Width,p.Y*canvas.Height)).ToArray();if(points.Length==0){var empty=new Region();empty.MakeEmpty();return empty;}
        float radius=cut.Width/2;using var path=new GraphicsPath(FillMode.Winding);
        path.AddRectangle(new RectangleF(points[0].X-radius,points[0].Y-radius,cut.Width,cut.Width));
        // Sweep the axis-aligned cursor square exactly along each segment.
        for(int i=1;i<points.Length;i++)
        {
            var a=points[i-1];var b=points[i];if(a==b)continue;
            var corners=new[]{new PointF(0,0),new(cut.Width,0),new(cut.Width,cut.Width),new(0,cut.Width)};
            var cloud=new[]{a,b}.SelectMany(p=>corners.Select(c=>new PointF(p.X-radius+c.X,p.Y-radius+c.Y))).Distinct().OrderBy(p=>p.X).ThenBy(p=>p.Y).ToArray();
            static float Cross(PointF a,PointF b,PointF c)=>(b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
            var hull=new List<PointF>();foreach(var p in cloud){while(hull.Count>=2&&Cross(hull[^2],hull[^1],p)<=0)hull.RemoveAt(hull.Count-1);hull.Add(p);}int lower=hull.Count;
            for(int k=cloud.Length-2;k>=0;k--){var p=cloud[k];while(hull.Count>lower&&Cross(hull[^2],hull[^1],p)<=0)hull.RemoveAt(hull.Count-1);hull.Add(p);}hull.RemoveAt(hull.Count-1);path.AddPolygon(hull.ToArray());
        }
        var result=new Region(path);
        if(cut.Clip is { } clip)result.Intersect(PixelClip(clip,canvas));
        return result;
    }
    internal static RectangleF PixelClip(RectangleF clip,Size canvas)=>RectangleF.FromLTRB(
        MathF.Round(clip.Left*canvas.Width),MathF.Round(clip.Top*canvas.Height),
        MathF.Round(clip.Right*canvas.Width),MathF.Round(clip.Bottom*canvas.Height));
    internal static void ApplyVisibility(Region region,DrawingItem item,Size canvas)
    {
        if(item.Clip is { } clip)region.Intersect(PixelClip(clip,canvas));
        if(item.Cuts is not null)foreach(var cut in item.Cuts){using var mask=CutRegion(cut,canvas);region.Exclude(mask);}
    }
    internal static void ApplyVisibility(Graphics graphics,DrawingItem item,Size canvas)
    {
        if(item.Clip is { } clip)graphics.IntersectClip(PixelClip(clip,canvas));
        if(item.Cuts is not null)foreach(var cut in item.Cuts){using var mask=CutRegion(cut,canvas);graphics.ExcludeClip(mask);}
    }
    internal static GraphicsPath TextBackground(GraphicsPath glyph){var path=new GraphicsPath();if(glyph.PointCount>0){var box=glyph.GetBounds();box.Inflate(3,3);path.AddRectangle(box);}return path;}
    internal static GraphicsPath Shadow(GraphicsPath glyph,int offset){var path=(GraphicsPath)glyph.Clone();using var transform=new Matrix();transform.Translate(offset,offset);path.Transform(transform);return path;}
    internal static Region TextRegion(DrawingItem item,GraphicsPath glyph)
    {
        var region=new Region(glyph);var style=item.Style;
        if(style.BackgroundTransparency<100){using var bg=TextBackground(glyph);region.Union(bg);}
        if(style.OutlineWidth>0&&glyph.PointCount>0){using var wide=(GraphicsPath)glyph.Clone();using var pen=new Pen(Color.Black,style.OutlineWidth*2){LineJoin=LineJoin.Round};wide.Widen(pen);region.Union(wide);}
        if(style.ShadowOffset>0&&style.ShadowTransparency<100){using var shadow=Shadow(glyph,style.ShadowOffset);region.Union(shadow);}return region;
    }
    internal static void PaintText(Graphics g,DrawingItem item,GraphicsPath glyph,bool alpha)
    {
        var style=item.Style;int opacity=alpha?100-style.Transparency:100;
        Color Ink(int color,int transparency=0)=>Color.FromArgb(Math.Clamp(opacity*(100-transparency)*255/10000,0,255),Color.FromArgb(color));
        if(style.BackgroundTransparency<100){using var background=TextBackground(glyph);using var ink=new SolidBrush(Ink(style.TextBackground,style.BackgroundTransparency));g.FillPath(ink,background);}
        if(style.ShadowOffset>0&&style.ShadowTransparency<100){using var shadow=Shadow(glyph,style.ShadowOffset);using var ink=new SolidBrush(Ink(style.ShadowColor,style.ShadowTransparency));g.FillPath(ink,shadow);}
        if(style.OutlineWidth>0){using var pen=new Pen(Ink(style.OutlineColor),style.OutlineWidth*2){LineJoin=LineJoin.Round};g.DrawPath(pen,glyph);}
        using var brush=new SolidBrush(Ink(style.Color));g.FillPath(brush,glyph);
    }
}
