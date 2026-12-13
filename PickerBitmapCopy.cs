using System.ComponentModel;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;

// Cache the immutable bitmap in a memory DC. BitBlt copies only requested strips;
// GDI+ otherwise reconverts a large indexed source even for a one-pixel line.
internal sealed class PickerBitmapCopy:IDisposable
{
    [DllImport("gdi32.dll",SetLastError=true)]static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr value);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr value);
    [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll",SetLastError=true)]static extern bool BitBlt(IntPtr target,int x,int y,int width,int height,IntPtr source,int sx,int sy,uint operation);
    IntPtr dc,bitmap,previous;
    internal PickerBitmapCopy(Bitmap image)
    {
        try
        {
            bitmap=image.GetHbitmap();dc=CreateCompatibleDC(IntPtr.Zero);if(dc==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());previous=SelectObject(dc,bitmap);if(previous==IntPtr.Zero||previous==(IntPtr)(-1))throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        catch{Dispose();throw;}
    }
    internal void Copy(IntPtr target,Point destination,Rectangle source)
    {
        if(!BitBlt(target,destination.X,destination.Y,source.Width,source.Height,dc,source.X,source.Y,0x00CC0020))throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    public void Dispose(){if(dc!=IntPtr.Zero){if(previous!=IntPtr.Zero&&previous!=(IntPtr)(-1))SelectObject(dc,previous);DeleteDC(dc);dc=IntPtr.Zero;}if(bitmap!=IntPtr.Zero){DeleteObject(bitmap);bitmap=IntPtr.Zero;}}
}
