using System.Runtime.InteropServices;
namespace FreedomSnapRec;

// WorkingArea does not reserve an auto-hide taskbar even while it is revealed.
internal static class VisibleTaskbarWorkArea
{
    [StructLayout(LayoutKind.Sequential)]struct Rect{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string name,string? title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string name,string? title);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out Rect bounds);
    internal static Rectangle Exclude(Rectangle work,Rectangle screen,Rectangle taskbar)
    {
        if(!work.IntersectsWith(taskbar)||!screen.IntersectsWith(taskbar))return work;
        if(taskbar.Width>=taskbar.Height)
        {
            if(taskbar.Top<=screen.Top&&taskbar.Bottom>work.Top)work=Rectangle.FromLTRB(work.Left,Math.Min(work.Bottom-1,taskbar.Bottom),work.Right,work.Bottom);
            else if(taskbar.Bottom>=screen.Bottom&&taskbar.Top<work.Bottom)work=Rectangle.FromLTRB(work.Left,work.Top,work.Right,Math.Max(work.Top+1,taskbar.Top));
        }
        else
        {
            if(taskbar.Left<=screen.Left&&taskbar.Right>work.Left)work=Rectangle.FromLTRB(Math.Min(work.Right-1,taskbar.Right),work.Top,work.Right,work.Bottom);
            else if(taskbar.Right>=screen.Right&&taskbar.Left<work.Right)work=Rectangle.FromLTRB(work.Left,work.Top,Math.Max(work.Left+1,taskbar.Left),work.Bottom);
        }
        return work;
    }
    internal static Rectangle ForScreen(Screen screen)
    {
        var work=screen.WorkingArea;
        void Apply(IntPtr window){if(window!=IntPtr.Zero&&IsWindowVisible(window)&&GetWindowRect(window,out var r))work=Exclude(work,screen.Bounds,Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom));}
        Apply(FindWindow("Shell_TrayWnd",null));
        IntPtr next=IntPtr.Zero;while((next=FindWindowEx(IntPtr.Zero,next,"Shell_SecondaryTrayWnd",null))!=IntPtr.Zero)Apply(next);
        return work;
    }
}
