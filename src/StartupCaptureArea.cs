namespace FreedomSnapRec;
internal static class StartupCaptureArea
{
    internal static Rectangle Fit(Rectangle saved,IReadOnlyList<Rectangle> monitors)
    {
        if(monitors.Count==0||monitors.Any(m=>m.Contains(saved)))return saved;
        // Prefer the monitor that already contains most of the saved area. If it
        // was disconnected, choose the nearest remaining monitor instead.
        var monitor=monitors.OrderByDescending(m=>Overlap(saved,m)).ThenBy(m=>Distance(saved,m)).First();
        int width=Math.Min(saved.Width,monitor.Width),height=Math.Min(saved.Height,monitor.Height);
        return new Rectangle(Math.Clamp(saved.X,monitor.Left,monitor.Right-width),Math.Clamp(saved.Y,monitor.Top,monitor.Bottom-height),width,height);
    }
    static long Overlap(Rectangle a,Rectangle b){var intersection=Rectangle.Intersect(a,b);return (long)Math.Max(0,intersection.Width)*Math.Max(0,intersection.Height);}
    static double Distance(Rectangle a,Rectangle b)
    {
        double x=a.X+a.Width/2.0,y=a.Y+a.Height/2.0;
        double dx=x-Math.Clamp(x,b.Left,b.Right),dy=y-Math.Clamp(y,b.Top,b.Bottom);return dx*dx+dy*dy;
    }
    internal static Rectangle Restore(Settings settings,IReadOnlyList<Rectangle> monitors)
    {
        var restored=Fit(settings.CaptureTarget=="Rectangle"?settings.Area:settings.RectangleArea??new Rectangle(100,150,600,448),monitors);
        if(settings.CaptureTarget=="Rectangle"){settings.Area=restored;settings.RectangleArea=restored;}
        else if(settings.CaptureTarget!="NoRecording"&&settings.RectangleArea.HasValue)settings.RectangleArea=restored;
        return restored;
    }
}
