using System.Runtime.InteropServices;
using System.ComponentModel;
namespace FreedomSnapRec;
// Actual pixel size, centered on the eraser's point; native resources are owned here.
internal sealed class EraserCursor:IDisposable
{
    [StructLayout(LayoutKind.Sequential)]struct IconInfo{[MarshalAs(UnmanagedType.Bool)]public bool Icon;public uint X,Y;public IntPtr Mask,Color;}
    [DllImport("user32.dll",SetLastError=true)]static extern IntPtr CreateIconIndirect(ref IconInfo info);
    [DllImport("user32.dll")]static extern bool GetIconInfo(IntPtr cursor,out IconInfo info);
    [StructLayout(LayoutKind.Sequential)]struct NativeBitmap{public int Type,Width,Height,RowBytes;public ushort Planes,Bits;public IntPtr Data;}
    [DllImport("gdi32.dll",EntryPoint="GetObjectW")]static extern int GetBitmap(IntPtr obj,int count,out NativeBitmap bitmap);
    [DllImport("user32.dll")]static extern bool DestroyCursor(IntPtr cursor);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
    Cursor? cursor;IntPtr handle;int size;
    internal Cursor ForSize(int pixels)
    {
        pixels=Math.Clamp(pixels,1,200);if(cursor is not null&&size==pixels)return cursor;
        Dispose();using var bitmap=Image(pixels);using var mask=new Bitmap(pixels,pixels,System.Drawing.Imaging.PixelFormat.Format1bppIndexed);
        var info=new IconInfo{X=(uint)(pixels/2),Y=(uint)(pixels/2),Mask=mask.GetHbitmap(),Color=bitmap.GetHbitmap(Color.Black)};
        try{handle=CreateIconIndirect(ref info);if(handle==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());cursor=new Cursor(handle);size=pixels;return cursor;}finally{DeleteObject(info.Mask);DeleteObject(info.Color);}
    }
    internal static Bitmap Image(int size)
    {
        var bitmap=new Bitmap(size,size,System.Drawing.Imaging.PixelFormat.Format32bppArgb);using var g=Graphics.FromImage(bitmap);g.Clear(Color.Black);int border=Math.Min(3,(size+1)/2);if(size>border*2)g.FillRectangle(Brushes.White,border,border,size-border*2,size-border*2);return bitmap;
    }
    internal static Size NativeSize(Cursor cursor)
    {
        if(!GetIconInfo(cursor.Handle,out var info))throw new Win32Exception();
        try{if(GetBitmap(info.Color,Marshal.SizeOf<NativeBitmap>(),out var bitmap)==0)throw new Win32Exception();return new(bitmap.Width,bitmap.Height);}finally{DeleteObject(info.Color);DeleteObject(info.Mask);}
    }
    public void Dispose(){cursor?.Dispose();cursor=null;if(handle!=IntPtr.Zero){DestroyCursor(handle);handle=IntPtr.Zero;}size=0;}
}
