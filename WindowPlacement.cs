namespace FreedomSnapRec;
internal static class WindowPlacement
{
    internal static void PlaceWarning(Form dialog,Form? owner)
    {
        var anchor=owner is null?Screen.FromPoint(Cursor.Position).WorkingArea:
            owner.WindowState==FormWindowState.Minimized?owner.RestoreBounds:owner.Bounds;
        var work=Screen.FromRectangle(anchor).WorkingArea;
        dialog.StartPosition=FormStartPosition.Manual;
        dialog.Bounds=WarningBounds(anchor,dialog.Size,work);
    }
    internal static Rectangle WarningBounds(Rectangle anchor,Size size,Rectangle work)
    {
        var fit=new Size(Math.Min(size.Width,work.Width),Math.Min(size.Height,work.Height));
        return new Rectangle(
            Math.Clamp(anchor.Left+(anchor.Width-fit.Width)/2,work.Left,work.Right-fit.Width),
            Math.Clamp(anchor.Top+(anchor.Height-fit.Height)/2,work.Top,work.Bottom-fit.Height),
            fit.Width,fit.Height);
    }
    internal static Point Restore(Point position,Size size,IEnumerable<Rectangle> workingAreas)
    {
        var areas=workingAreas.Where(r=>r.Width>0&&r.Height>0).ToArray();if(areas.Length==0)return position;
        var bounds=new Rectangle(position,size);
        var area=areas.OrderByDescending(r=>{var intersection=Rectangle.Intersect(r,bounds);return (long)Math.Max(0,intersection.Width)*Math.Max(0,intersection.Height);})
            .ThenBy(r=>Math.Pow(Math.Clamp((double)position.X,r.Left,r.Right)-position.X,2)+Math.Pow(Math.Clamp((double)position.Y,r.Top,r.Bottom)-position.Y,2)).First();
        return new Point(Math.Clamp(position.X,area.Left,area.Right-Math.Min(size.Width,area.Width)),Math.Clamp(position.Y,area.Top,area.Bottom-Math.Min(size.Height,area.Height)));
    }
}
