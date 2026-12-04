using System.Runtime.InteropServices;
namespace FreedomSnapRec;

// Used when excluded app windows are restored into a screenshot. Retain the
// cursor at acquisition time and draw it after those windows, exactly once.
internal sealed class ScreenshotCursorSnapshot : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]struct CursorInfo{internal int Size,Flags;internal IntPtr Handle;internal Point Position;}
    [StructLayout(LayoutKind.Sequential)]struct IconInfo{[MarshalAs(UnmanagedType.Bool)]internal bool Icon;internal int X,Y;internal IntPtr Mask,Color;}
    [DllImport("user32.dll")]static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")]static extern IntPtr CopyIcon(IntPtr icon);
    [DllImport("user32.dll")]static extern bool GetIconInfo(IntPtr icon,out IconInfo info);
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")]static extern bool DrawIconEx(IntPtr dc,int x,int y,IntPtr icon,int width,int height,int frame,IntPtr brush,int flags);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr bitmap);
    [StructLayout(LayoutKind.Sequential)]struct DibInfo{internal int Size,Width,Height;internal ushort Planes,Bits;internal int Compression,Bytes,X,Y,Colors,Important;}
    [DllImport("gdi32.dll")]static extern IntPtr CreateCompatibleDC(IntPtr source);
    [DllImport("gdi32.dll")]static extern IntPtr CreateDIBSection(IntPtr dc,ref DibInfo info,int colors,out IntPtr bits,IntPtr section,int offset);
    [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr item);
    [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")]static extern bool GdiFlush();
    IntPtr icon;readonly Point position,hotspot;readonly Size imageSize;
    ScreenshotCursorSnapshot(IntPtr icon,Point position,Point hotspot){this.icon=icon;this.position=position;this.hotspot=hotspot;if(icon!=IntPtr.Zero){using var view=Icon.FromHandle(icon);imageSize=view.Size;}}
    internal static ScreenshotCursorSnapshot? Capture()
    {
        var cursor=new CursorInfo{Size=Marshal.SizeOf<CursorInfo>()};if(!GetCursorInfo(ref cursor)||(cursor.Flags&1)==0)return null;
        IntPtr copy=CopyIcon(CursorAnimation.Image(cursor.Handle,System.Diagnostics.Stopwatch.GetTimestamp()));if(copy==IntPtr.Zero)return null;
        if(!GetIconInfo(copy,out var info)){DestroyIcon(copy);return null;}
        try{return new(copy,cursor.Position,new Point(info.X,info.Y));}
        finally{if(info.Mask!=IntPtr.Zero)DeleteObject(info.Mask);if(info.Color!=IntPtr.Zero)DeleteObject(info.Color);}
    }
    internal void Composite(Rectangle bounds,byte[] pixels)
        =>CompositeScaled(bounds,bounds.Size,pixels);

    internal void CompositeScaled(Rectangle display,Size size,byte[] pixels)
    {
        if(icon==IntPtr.Zero||display.Width<=0||display.Height<=0||size.Width<=0||size.Height<=0)return;
        var cursor=MapIcon(display,size,position,hotspot,imageSize);
        var clip=Rectangle.Intersect(new Rectangle(Point.Empty,size),cursor);if(clip.Width<=0||clip.Height<=0)return;
        IntPtr dc=CreateCompatibleDC(IntPtr.Zero),bitmap=IntPtr.Zero,previous=IntPtr.Zero;
        if(dc==IntPtr.Zero)throw new IOException(L.T("screenshot.cursorFailed"));
        try
        {
            var info=new DibInfo{Size=Marshal.SizeOf<DibInfo>(),Width=clip.Width,Height=-clip.Height,Planes=1,Bits=32};
            bitmap=CreateDIBSection(dc,ref info,0,out var bits,IntPtr.Zero,0);if(bitmap==IntPtr.Zero)throw new IOException(L.T("screenshot.cursorFailed"));
            previous=SelectObject(dc,bitmap);if(previous==IntPtr.Zero||previous==new IntPtr(-1))throw new IOException(L.T("screenshot.cursorFailed"));
            int stride=clip.Width*4;
            for(int y=0;y<clip.Height;y++)Marshal.Copy(pixels,((clip.Top+y)*size.Width+clip.Left)*4,bits+y*stride,stride);
            if(!DrawIconEx(dc,cursor.Left-clip.Left,cursor.Top-clip.Top,icon,cursor.Width,cursor.Height,0,IntPtr.Zero,3))throw new IOException(L.T("screenshot.cursorFailed"));
            GdiFlush();
            for(int y=0;y<clip.Height;y++){int offset=((clip.Top+y)*size.Width+clip.Left)*4;Marshal.Copy(bits+y*stride,pixels,offset,stride);for(int x=3;x<stride;x+=4)pixels[offset+x]=255;}
        }
        finally{if(previous!=IntPtr.Zero&&previous!=new IntPtr(-1))SelectObject(dc,previous);if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);DeleteDC(dc);}
    }

    internal static Rectangle MapIcon(Rectangle display,Size output,Point position,Point hotspot,Size iconSize)
    {
        double x=output.Width/(double)display.Width,y=output.Height/(double)display.Height;
        int pointerX=(int)Math.Floor((position.X-display.Left)*x),pointerY=(int)Math.Floor((position.Y-display.Top)*y);
        int width=Math.Max(1,(int)Math.Round(iconSize.Width*x)),height=Math.Max(1,(int)Math.Round(iconSize.Height*y));
        return new Rectangle(pointerX-(int)(hotspot.X*x),pointerY-(int)(hotspot.Y*y),width,height);
    }

    public void Dispose(){if(icon!=IntPtr.Zero){DestroyIcon(icon);icon=IntPtr.Zero;}}
}
