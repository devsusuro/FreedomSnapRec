using System.Diagnostics;
using System.Drawing.Drawing2D;
namespace FreedomSnapRec;
internal sealed class MouseEffectWindow:IDisposable
{
    readonly List<MouseEffectWindow> extra=new();readonly PassiveOverlaySurface surface=new();
    (int Size,int Maximum,int Thickness,Color Color)? rasterKey;
    internal IntPtr Handle=>surface.Handle;internal bool Visible=>surface.Visible;
    internal PassiveOverlaySurface Surface=>surface;
    internal void Update(MouseEffectOptions options,MouseEffectFrame frame,bool show)
    {
        int index=0;
        void Present(Point center,float size,int maximum,int thickness,Color color,int opacity)
        {
            if(opacity<=0)return;MouseEffectWindow window;
            if(index==0)window=this;else{while(extra.Count<index)extra.Add(new());window=extra[index-1];}
            index++;window.Present(center,Math.Max(2,(int)size),maximum,thickness,color,opacity);
        }
        if(show)
        {
            if(options.Highlight&&frame.CursorVisible)Present(frame.Position,options.HighlightSize,options.HighlightSize,0,Color.FromArgb(options.Red,options.Green,options.Blue),options.Opacity);
            foreach(var click in frame.Clicks)
            {
                var c=options.Click(click.Button);double elapsed=Stopwatch.GetElapsedTime(click.Timestamp,frame.Timestamp).TotalMilliseconds;
                if(!c.Enabled||elapsed<0||elapsed>=c.DurationMs)continue;
                float progress=(float)(elapsed/c.DurationMs),scale=c.Animation=="Grow"?.15f+.85f*progress:c.Animation=="Shrink"?1-.85f*progress:1;
                Present(click.Position,c.Size*scale,c.Size,c.Shape=="Ring"?c.Thickness:0,Color.FromArgb(c.Red,c.Green,c.Blue),(int)(c.Opacity*(1-progress)));
            }
        }
        if(index==0)surface.Hide();for(int i=Math.Max(0,index-1);i<extra.Count;i++)extra[i].Hide();
    }
    void Present(Point center,int size,int maximum,int thickness,Color color,int opacity)
    {
        const int padding=3;int extent=Math.Max(maximum,size)+padding*2;
        var key=(size,maximum,thickness,color);var bounds=new Rectangle(center.X-extent/2,center.Y-extent/2,extent,extent);
        if(rasterKey==key){surface.MoveTo(bounds.Location);surface.SetOpacity(opacity);if(!surface.Visible)surface.Show();return;}
        // Keep the native client rectangle at the maximum animation size. Only
        // the ellipse changes, so growing rings cannot hit a previous window edge.
        float left=(extent-size)/2f,top=left;using var path=new GraphicsPath();path.AddEllipse(left,top,size,size);
        if(thickness>0&&size>thickness*2)path.AddEllipse(left+thickness,top+thickness,size-thickness*2,size-thickness*2);
        var region=new Region(path);var image=new Bitmap(extent,extent);image.SetResolution(96,96);
        using(var g=Graphics.FromImage(image)){g.Clear(color);}
        surface.Present(image,region,bounds,opacity);rasterKey=key;
    }
    internal void Hide(){surface.Hide();foreach(var item in extra)item.Hide();}
    public void Dispose(){foreach(var w in extra)w.Dispose();surface.Dispose();}
}
