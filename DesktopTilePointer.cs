using System.Runtime.InteropServices;

namespace FreedomSnapRec;

internal sealed record DesktopTilePointer(DesktopTilePointer.Sample Info,byte[]? Shape)
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Sample
    {
        internal long Timestamp;
        internal int X,Y,Visible,Type,Width,Height,Pitch,Length;
        internal uint Version;
    }
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]
    internal static extern int rr_read_desktop_tile_state(IntPtr capture,[Out]byte[] pixels,int length,out Sample pointer,out long shapeTimestamp,int needPixels,out Rectangle embeddedBounds);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]
    internal static extern int rr_desktop_tile_pointer_shape(IntPtr capture,[Out]byte[] bytes,int length);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern void rr_draw_desktop_pointer([In,Out]byte[] canvas,int x,int y,int w,int h,in Sample pointer,byte[] shape);

    internal long ShapeTimestamp{get;init;}
    internal Rectangle EmbeddedBounds{get;init;}
    internal Size Size=>new(Info.Width,Info.Type==1?Info.Height/2:Info.Height);
    internal void Draw(byte[] pixels,Rectangle area,Point position)
    {
        var placed=Info;
        placed.X=position.X;placed.Y=position.Y;
        rr_draw_desktop_pointer(pixels,area.X,area.Y,area.Width,area.Height,placed,Shape!);
    }
}
