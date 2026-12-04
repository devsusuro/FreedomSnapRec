namespace FreedomSnapRec;
internal static class CaptureMovement
{
    internal static Rectangle Clamp(Rectangle area,Rectangle monitor)
    {
        if(area.Width>monitor.Width||area.Height>monitor.Height)throw new InvalidOperationException(L.T("ui.120"));
        return new Rectangle(Math.Clamp(area.X,monitor.Left,monitor.Right-area.Width),Math.Clamp(area.Y,monitor.Top,monitor.Bottom-area.Height),area.Width,area.Height);
    }
    internal static void Validate(Rectangle area,Size size,Rectangle monitor)
    {
        if(area.Size!=size)throw new InvalidOperationException(L.T("ui.121"));
        if(!monitor.Contains(area))throw new InvalidOperationException(L.T("ui.122"));
    }
}
