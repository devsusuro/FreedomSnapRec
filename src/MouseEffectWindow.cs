using System.Diagnostics;
using System.Drawing.Drawing2D;
namespace FreedomSnapRec;
internal sealed class MouseEffectWindow:IDisposable
{
    readonly List<MouseEffectWindow> extra=new();readonly PassiveOverlaySurface surface=new(){PreserveOrder=true};
    static readonly TimeSpan UnusedWindowLifetime=TimeSpan.FromSeconds(2);
    long lastPresentedAt;
    (int Size,int Maximum,int Thickness,Color Color)? rasterKey;
    internal IntPtr Handle=>surface.Handle;internal bool Visible=>surface.Visible;
    internal PassiveOverlaySurface Surface=>surface;
    internal Action? LayersShown;
    internal IEnumerable<IntPtr> VisibleLayerHandles
    {
        get
        {
            for(int i=extra.Count-1;i>=0;i--)
                if(extra[i].Visible)yield return extra[i].Handle;
            if(Visible)yield return Handle;
        }
    }
    internal void Update(MouseEffectOptions options,MouseEffectFrame frame,bool show)
    {
        int index=0;
        bool layerShown=false;
        void Present(Point center,float size,int maximum,int thickness,Color color,int alpha)
        {
            MouseEffectWindow window;
            if(index==0)window=this;else{while(extra.Count<index)extra.Add(new());window=extra[index-1];}
            index++;
            layerShown|=!window.Visible;
            window.lastPresentedAt=frame.Timestamp;
            window.Present(center,Math.Max(2,(int)size),maximum,thickness,color,alpha);
        }
        if(show)
        {
            if(options.Highlight&&frame.CursorVisible&&options.Opacity>0)
                Present(frame.Position,options.HighlightSize,options.HighlightSize,0,Color.FromArgb(options.Red,options.Green,options.Blue),PassiveOverlaySurface.OpacityToAlpha(options.Opacity));
            foreach(var click in frame.Clicks)
            {
                var c=options.Click(click.Button);
                if(MouseEffectRenderer.TryClick(c,click.Timestamp,frame.Timestamp,out float size,out _,out int alpha))
                    Present(click.Position,size,c.Size,c.Shape=="Ring"?c.Thickness:0,Color.FromArgb(c.Red,c.Green,c.Blue),alpha);
            }
        }
        if(index==0)surface.Hide();
        RetireUnusedWindows(Math.Max(0,index-1),frame.Timestamp);
        if(layerShown)LayersShown?.Invoke();
    }
    internal IntPtr PlaceLayersBelow(IntPtr above)
    {
        if(above==IntPtr.Zero)return Visible?Handle:IntPtr.Zero;
        foreach(var handle in VisibleLayerHandles)
        {
            TextOverlayWindow.PlaceWindowBelow(handle,above);
            above=handle;
        }
        return above;
    }
    void Present(Point center,int size,int maximum,int thickness,Color color,int alpha)
    {
        const int padding=3;int extent=Math.Max(maximum,size)+padding*2;
        var key=(size,maximum,thickness,color);var bounds=new Rectangle(center.X-extent/2,center.Y-extent/2,extent,extent);
        if(rasterKey==key){surface.MoveTo(bounds.Location);surface.SetAlpha(alpha);if(!surface.Visible)surface.Show();return;}
        // Keep the native client rectangle at the maximum animation size. Only
        // the ellipse changes, so growing rings cannot hit a previous window edge.
        float left=(extent-size)/2f,top=left;using var path=new GraphicsPath();path.AddEllipse(left,top,size,size);
        if(thickness>0&&size>thickness*2)path.AddEllipse(left+thickness,top+thickness,size-thickness*2,size-thickness*2);
        var region=new Region(path);
        var image=surface.Image;
        try
        {
            if(image is null||image.Width!=extent||image.Height!=extent||rasterKey?.Color!=color)
            {
                image=new Bitmap(extent,extent);image.SetResolution(96,96);
                using var graphics=Graphics.FromImage(image);graphics.Clear(color);
            }
            rasterKey=null;
            surface.PresentWithAlpha(image,region,bounds,alpha);
            rasterKey=key;
        }
        finally
        {
            if(!ReferenceEquals(surface.Image,image))image?.Dispose();
            if(!ReferenceEquals(surface.Shape,region))region.Dispose();
        }
    }
    void RetireUnusedWindows(int used,long now)
    {
        for(int i=extra.Count-1;i>=used;i--)
        {
            var window=extra[i];
            if(Stopwatch.GetElapsedTime(window.lastPresentedAt,now)>=UnusedWindowLifetime)
            {
                window.Dispose();
                extra.RemoveAt(i);
            }
            else window.surface.Hide();
        }
    }
    internal void Hide()
    {
        surface.Hide();
        if(extra.Count!=0)RetireUnusedWindows(0,Stopwatch.GetTimestamp());
    }
    public void Dispose(){foreach(var w in extra)w.Dispose();surface.Dispose();}
}
