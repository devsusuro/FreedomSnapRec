using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal static class HdrCursorRenderer
{
    [StructLayout(LayoutKind.Sequential)]struct IconInfo{[MarshalAs(UnmanagedType.Bool)]public bool Icon;public int X,Y;public IntPtr Mask,Color;}
    [DllImport("user32.dll")]static extern IntPtr CopyIcon(IntPtr value);
    [DllImport("user32.dll")]static extern bool GetIconInfo(IntPtr value,out IconInfo info);
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr value);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr value);
    internal sealed record Layer(byte[] Black,byte[] White,Size Size,Point Position);
    internal static bool SameShape(Layer? first,Layer? second)=>first is null?second is null:
        second is not null&&first.Size==second.Size&&
        first.Black.AsSpan().SequenceEqual(second.Black)&&first.White.AsSpan().SequenceEqual(second.White);
    internal static bool SamePixels(Layer? first,Layer? second)=>
        first?.Position==second?.Position&&SameShape(first,second);
    internal static void Composite(byte[] target,Size size,Point origin,MouseEffectFrame frame,int percent,double whiteNits)
    {var layer=Raster(size,origin,frame,percent);if(layer is not null)HdrLayerBlend.CursorPair(target,size,layer.Black,layer.White,layer.Size,layer.Position,whiteNits);}
    internal static void CompositeMapped(byte[] target,Size size,Rectangle display,MouseEffectFrame frame,int percent,double whiteNits,StationaryMouseHighlight? sample=null)
    {
        Layer? layer;
        if(sample is null||!sample.TryGetCursorLayer(frame,display,size,percent,out layer))
            layer=RasterMapped(size,display,frame,percent);
        if(layer is not null)HdrLayerBlend.CursorPair(target,size,layer.Black,layer.White,layer.Size,layer.Position,whiteNits);
    }
    internal static Layer? RasterMapped(Size size,Rectangle display,MouseEffectFrame frame,int percent,int padding=0,Workspace? workspace=null)
    {
        if(display.Width<=0||display.Height<=0||size.Width<=0||size.Height<=0)return null;
        float x=(float)size.Width/display.Width,y=(float)size.Height/display.Height;
        var position=new Point((int)Math.Round((frame.Position.X-display.X)*(double)x),(int)Math.Round((frame.Position.Y-display.Y)*(double)y));
        return RasterScaled(size,position,frame,percent,padding,x,y,workspace);
    }
    internal static Layer? Raster(Size size,Point origin,MouseEffectFrame frame,int percent,int padding=0)
        =>RasterScaled(size,new Point(frame.Position.X-origin.X,frame.Position.Y-origin.Y),frame,percent,padding,1,1);
    internal static Layer? ClipVisible(Layer layer,Rectangle clip)
    {
        var bounds=Rectangle.Intersect(new Rectangle(layer.Position,layer.Size),clip);
        if(bounds.Width<=0||bounds.Height<=0)return null;
        var black=MemoryMarshal.Cast<byte,uint>(layer.Black.AsSpan());
        var white=MemoryMarshal.Cast<byte,uint>(layer.White.AsSpan());
        const uint rgb=0x00ffffff;
        int left=bounds.Right,right=bounds.Left,top=bounds.Bottom,bottom=bounds.Top;
        for(int y=bounds.Top;y<bounds.Bottom;y++)
        {
            int index=(y-layer.Position.Y)*layer.Size.Width+bounds.Left-layer.Position.X;
            for(int x=bounds.Left;x<bounds.Right;x++,index++)
            {
                // A pixel passing both backgrounds through has no effect,
                // including transparent pixels inside a monochrome cursor.
                if((black[index]&rgb)==0&&(white[index]&rgb)==rgb)continue;
                left=Math.Min(left,x);right=Math.Max(right,x+1);
                top=Math.Min(top,y);bottom=Math.Max(bottom,y+1);
            }
        }
        if(right<=left)return null;
        var size=new Size(right-left,bottom-top);
        var clippedBlack=new byte[size.Width*size.Height*4];
        var clippedWhite=new byte[clippedBlack.Length];
        var blackPixels=MemoryMarshal.Cast<byte,uint>(clippedBlack.AsSpan());
        var whitePixels=MemoryMarshal.Cast<byte,uint>(clippedWhite.AsSpan());
        for(int y=top,dst=0;y<bottom;y++)
        {
            int src=(y-layer.Position.Y)*layer.Size.Width+left-layer.Position.X;
            for(int x=left;x<right;x++,src++,dst++)
            {
                blackPixels[dst]=black[src]&rgb;
                whitePixels[dst]=white[src]&rgb;
            }
        }
        return new(clippedBlack,clippedWhite,size,new Point(left,top));
    }
    static Rectangle CursorBounds(Point anchor,Size icon,IconInfo info,float sx,float sy,int padding)
        =>new(anchor.X-(int)(info.X*sx)-padding,anchor.Y-(int)(info.Y*sy)-padding,
            Math.Max(1,(int)(icon.Width*sx))+padding*2,Math.Max(1,(int)(icon.Height*sy))+padding*2);
    internal sealed class Workspace:IDisposable
    {
        Bitmap? bitmap;
        Graphics? graphics;
        readonly Layer?[] layers=new Layer?[2];
        int slot;
        internal Layer Draw(Icon icon,Rectangle bounds,int padding)
        {
            if(bitmap is null||bitmap.Size!=bounds.Size)
            {
                Dispose();bitmap=new Bitmap(bounds.Width,bounds.Height,PixelFormat.Format32bppArgb);
                graphics=Graphics.FromImage(bitmap);
                graphics.InterpolationMode=InterpolationMode.HighQualityBicubic;
            }
            slot^=1;
            var layer=layers[slot];
            if(layer is null||layer.Size!=bounds.Size)
            {
                int length=checked(bounds.Width*bounds.Height*4);
                layer=new(new byte[length],new byte[length],bounds.Size,bounds.Location);
            }
            else if(layer.Position!=bounds.Location)layer=layer with{Position=bounds.Location};
            layers[slot]=layer;
            var g=graphics!;
            g.SmoothingMode=padding>0?SmoothingMode.AntiAlias:SmoothingMode.Default;
            var area=new Rectangle(padding,padding,bounds.Width-2*padding,bounds.Height-2*padding);
            g.Clear(Color.Black);g.DrawIcon(icon,area);HdrOverlayComposer.CopyPixels(bitmap,layer.Black);
            g.Clear(Color.White);g.DrawIcon(icon,area);HdrOverlayComposer.CopyPixels(bitmap,layer.White);
            return layer;
        }
        public void Dispose(){graphics?.Dispose();graphics=null;bitmap?.Dispose();bitmap=null;}
    }
    static Layer? RasterScaled(Size size,Point anchor,MouseEffectFrame frame,int percent,int padding,float scaleX,float scaleY,Workspace? workspace=null)
    {
        if(!frame.CursorVisible||frame.Cursor==IntPtr.Zero)return null;IntPtr copy=CopyIcon(CursorAnimation.Image(frame.Cursor,frame.Timestamp));if(copy==IntPtr.Zero)return null;
        try
        {
            if(!GetIconInfo(copy,out var info))return null;
            try
            {
                using var icon=Icon.FromHandle(copy);float scale=Math.Clamp(percent,50,300)/100f;
                scaleX*=scale;scaleY*=scale;
                var bounds=CursorBounds(anchor,icon.Size,info,scaleX,scaleY,padding);
                if(!bounds.IntersectsWith(new Rectangle(Point.Empty,size)))return null;
                if(workspace is not null)return workspace.Draw(icon,bounds,padding);
                using var temporary=new Workspace();return temporary.Draw(icon,bounds,padding);
            }
            finally{if(info.Mask!=IntPtr.Zero)DeleteObject(info.Mask);if(info.Color!=IntPtr.Zero)DeleteObject(info.Color);}
        }
        finally{DestroyIcon(copy);}
    }
}
