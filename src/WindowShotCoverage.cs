namespace FreedomSnapRec;

// One instance travels with one acquisition and its queued save. Never keep
// this on the form or on a reusable WGC session. Saving can complete out of order.
internal sealed class WindowShotCoverage
{
    readonly Rectangle[] monitors=Screen.AllScreens.Select(screen=>screen.Bounds).ToArray();
    Size movement;
    internal bool UsedPrintWindowFallback{get;set;}
    internal bool Outside{get;private set;}

    internal void Observe(Rectangle requested,Rectangle actual)
        =>movement=new Size(actual.X-requested.X,actual.Y-requested.Y);

    internal void CheckSavedArea(Rectangle saved)
    {
        saved.Offset(movement.Width,movement.Height);
        Outside=!Covered(saved,monitors);
    }

    // Subtract each monitor from the uncovered rectangle fragments. A virtual
    // desktop bounding box includes gaps, and cloned monitors can overlap.
    internal static bool Covered(Rectangle area,Rectangle[] screens)
    {
        if(area.Width<=0||area.Height<=0)return false;
        foreach(var screen in screens)if(screen.Contains(area))return true;
        var pending=new List<Rectangle>{area};
        foreach(var screen in screens)
        {
            for(int i=pending.Count-1;i>=0;i--)
            {
                var piece=pending[i];
                var hit=Rectangle.Intersect(piece,screen);
                if(hit.Width<=0||hit.Height<=0)continue;
                pending.RemoveAt(i);
                if(hit.Top>piece.Top)pending.Add(Rectangle.FromLTRB(piece.Left,piece.Top,piece.Right,hit.Top));
                if(hit.Bottom<piece.Bottom)pending.Add(Rectangle.FromLTRB(piece.Left,hit.Bottom,piece.Right,piece.Bottom));
                if(hit.Left>piece.Left)pending.Add(Rectangle.FromLTRB(piece.Left,hit.Top,hit.Left,hit.Bottom));
                if(hit.Right<piece.Right)pending.Add(Rectangle.FromLTRB(hit.Right,hit.Top,piece.Right,hit.Bottom));
            }
            if(pending.Count==0)return true;
        }
        return false;
    }
}
