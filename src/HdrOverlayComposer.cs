using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal sealed class HdrOverlayComposer:IDisposable
{
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_monitor_white_level(IntPtr monitor,out double nits);
    [DllImport("user32.dll")]static extern IntPtr MonitorFromPoint(Point point,uint flags);
    // Allocate on demand. Keep the last slot available for excess regions.
    const int MouseRasterSlots=8;
    readonly Func<Point,double>? whiteOverride;readonly Bitmap?[] mouseRasters=new Bitmap?[MouseRasterSlots];
    readonly byte[]?[] mousePixels=new byte[]?[MouseRasterSlots];
    readonly record struct HighlightRaster(Size Size,Point Center,MouseEffectOptions Style,
        Size Canvas=default,Rectangle Display=default,Point Offset=default);
    HighlightRaster? lastHighlight;
    long rasterVersion;
    const double DefaultWhiteNits=203;
    double white=DefaultWhiteNits;
    IntPtr whiteMonitor;
    long nextWhiteQuery;
    readonly IntPtr windowMonitor;
    internal HdrOverlayComposer(Func<Point,double>? whiteOverride=null):this(whiteOverride,IntPtr.Zero){}
    internal HdrOverlayComposer(Func<Point,double>? whiteOverride,IntPtr windowMonitor){this.whiteOverride=whiteOverride;this.windowMonitor=windowMonitor;}
    internal double WhiteNits=>white;
    internal double ReferenceWhite(Point origin)
    {
        if(whiteOverride is not null)return white=whiteOverride(origin);
        var monitor=windowMonitor!=IntPtr.Zero?windowMonitor:MonitorFromPoint(origin,0);
        if(monitor!=whiteMonitor)
        {
            whiteMonitor=monitor;
            white=DefaultWhiteNits;
            nextWhiteQuery=0;
        }
        long now=Environment.TickCount64;
        if(now>=nextWhiteQuery)
        {
            nextWhiteQuery=now+1000;
            if(monitor!=IntPtr.Zero&&rr_hdr_monitor_white_level(monitor,out double value)>=0&&
                double.IsFinite(value)&&value>0&&value<=10000)white=value;
        }
        return white;
    }
    internal bool Composite(byte[] target,Size canvas,Point origin,LiveWebcamCompanion? webcam,Settings s,MouseEffectFrame frame,bool cursor,bool textEnabled,TextOverlayRenderer? text,DrawingFrameRenderer drawing,DrawingSnapshot snapshot,Rectangle? display=null,WebcamOverlayFrame? finalWebcam=null,StationaryMouseHighlight? sample=null)
    {
        double reference=ReferenceWhite(origin);
        bool hasWebcam=finalWebcam.HasValue;
        if(finalWebcam is {} held)held.CompositeHdr(target,canvas.Width,reference);
        else if(s.WebcamSaveMode=="Overlay")hasWebcam=webcam?.CompositeHdr(target,reference)==true;
        var bounds=display is Rectangle area&&area.Width>0&&area.Height>0&&area.Size!=canvas?area:new Rectangle(origin,canvas);
        DrawEffects(target,canvas,bounds,s.MouseEffects,frame,reference);
        if(cursor)HdrCursorRenderer.CompositeMapped(target,canvas,bounds,frame,s.MouseEffects.CursorPercent,reference,sample);
        if(textEnabled)text?.CompositeHdr(target,canvas,reference);
        if(snapshot.Enabled)drawing.CompositeHdr(target,canvas,snapshot,reference);
        return hasWebcam;
    }
    internal void Effects(byte[] target,Size canvas,Point origin,MouseEffectOptions options,MouseEffectFrame frame,double reference)
        =>DrawEffects(target,canvas,new Rectangle(origin,canvas),options,frame,reference);
    void DrawEffects(byte[] target,Size canvas,Rectangle display,MouseEffectOptions options,MouseEffectFrame frame,double reference)
        =>DrawEffectRasters(canvas,display,options,frame,(pixels,bounds,_)=>HdrLayerBlend.Raster(target,canvas,pixels,bounds.Size,bounds.Location,reference));
    internal void DrawEffectRasters(Size canvas,Rectangle display,MouseEffectOptions options,MouseEffectFrame frame,Action<byte[],Rectangle,long> draw)
    {
        if(display.Width<=0||display.Height<=0)return;
        int capacity=frame.Clicks.Length+1;
        Span<Rectangle> regions=capacity<=129?stackalloc Rectangle[capacity]:new Rectangle[capacity];
        int count=MouseEffectRenderer.EffectBounds(options,frame,regions);
        if(count==0)return;
        bool highlightOnly=count==1&&options.Highlight&&options.Opacity>0&&frame.CursorVisible;
        var clip=Rectangle.Intersect(display,SystemInformation.VirtualScreen);
        double x=(double)canvas.Width/display.Width,y=(double)canvas.Height/display.Height;
        int merged=0;
        for(int i=0;i<count;i++)
        {
            var screen=Rectangle.Intersect(clip,regions[i]);
            if(screen.Width<=0||screen.Height<=0)continue;
            var visible=Rectangle.FromLTRB((int)Math.Floor((screen.Left-display.Left)*x),
                (int)Math.Floor((screen.Top-display.Top)*y),(int)Math.Ceiling((screen.Right-display.Left)*x),
                (int)Math.Ceiling((screen.Bottom-display.Top)*y));
            // Merge in pixels so fractional scaling cannot blend a pixel twice.
            for(int j=0;j<merged;)
            {
                if(!visible.IntersectsWith(regions[j])){j++;continue;}
                visible=Rectangle.Union(visible,regions[j]);
                regions[j]=regions[--merged];j=0;
            }
            regions[merged++]=visible;
        }
        for(int i=0;i<merged;i++)
        {
            var visible=regions[i];
            int slot=Math.Min(i,mouseRasters.Length-1);
            bool unscaled=display.Size==canvas;
            var rasterOrigin=new Point(display.X+visible.X,display.Y+visible.Y);
            HighlightRaster? highlight=null;
            if(highlightOnly)
            {
                // At 1:1 the circle depends only on its center inside the clipped bitmap.
                // Scaled drawing also depends on the transform's subpixel alignment.
                if(unscaled)
                {
                    var center=new Point(frame.Position.X-rasterOrigin.X,frame.Position.Y-rasterOrigin.Y);
                    highlight=new(visible.Size,center,options);
                }
                else highlight=new(visible.Size,frame.Position,options,canvas,display,visible.Location);
            }
            if(highlight.HasValue&&highlight==lastHighlight)
            {
                draw(mousePixels[slot]!,visible,rasterVersion);
                continue;
            }
            lastHighlight=null;
            var mouse=mouseRasters[slot];
            if(mouse is null||mouse.Size!=visible.Size){mouse?.Dispose();mouse=mouseRasters[slot]=new Bitmap(visible.Width,visible.Height,PixelFormat.Format32bppArgb);}
            using(var g=Graphics.FromImage(mouse))
            {
                g.Clear(Color.Transparent);
                if(unscaled)MouseEffectRenderer.Draw(g,options,frame,rasterOrigin,false);
                else MouseEffectRenderer.DrawEffectsMapped(g,options,frame,display,new Rectangle(-visible.X,-visible.Y,canvas.Width,canvas.Height));
            }
            int bytes=checked(visible.Width*visible.Height*4);
            var pixels=mousePixels[slot];
            if(pixels is null||pixels.Length!=bytes)pixels=mousePixels[slot]=new byte[bytes];
            CopyPixels(mouse,pixels);
            lastHighlight=highlight;
            rasterVersion++;
            // The raster is borrowed for this callback and may be rewritten next.
            draw(pixels,visible,rasterVersion);
        }
    }
    internal static byte[] Pixels(Bitmap image)
    {
        var pixels=new byte[checked(image.Width*image.Height*4)];
        CopyPixels(image,pixels);return pixels;
    }
    internal static void CopyPixels(Bitmap image,byte[] pixels)
    {
        var data=image.LockBits(new Rectangle(Point.Empty,image.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{for(int y=0;y<image.Height;y++)Marshal.Copy(data.Scan0+y*data.Stride,pixels,y*image.Width*4,image.Width*4);}finally{image.UnlockBits(data);}
    }
    public void Dispose(){foreach(var raster in mouseRasters)raster?.Dispose();Array.Clear(mouseRasters);Array.Clear(mousePixels);}
}
