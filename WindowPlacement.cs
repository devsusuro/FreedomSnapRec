namespace FreedomSnapRec;
internal static class WindowPlacement
{
    internal static Point Restore(Point position,Size size,IEnumerable<Rectangle> workingAreas)
    {
        var areas=workingAreas.Where(r=>r.Width>0&&r.Height>0).ToArray();if(areas.Length==0)return position;
        var bounds=new Rectangle(position,size);
        var area=areas.OrderByDescending(r=>{var intersection=Rectangle.Intersect(r,bounds);return (long)Math.Max(0,intersection.Width)*Math.Max(0,intersection.Height);})
            .ThenBy(r=>Math.Pow(Math.Clamp((double)position.X,r.Left,r.Right)-position.X,2)+Math.Pow(Math.Clamp((double)position.Y,r.Top,r.Bottom)-position.Y,2)).First();
        return new Point(Math.Clamp(position.X,area.Left,area.Right-Math.Min(size.Width,area.Width)),Math.Clamp(position.Y,area.Top,area.Bottom-Math.Min(size.Height,area.Height)));
    }
}
