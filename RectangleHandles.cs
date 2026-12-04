namespace FreedomSnapRec;
[Flags]internal enum RectEdges{None=0,Left=1,Right=2,Top=4,Bottom=8}
internal static class RectangleHandles
{
    internal static RectEdges Hit(Rectangle r,Point p,int tolerance=6)
    {
        if(!Rectangle.Inflate(r,tolerance,tolerance).Contains(p))return RectEdges.None;
        int left=Math.Abs(p.X-r.Left),right=Math.Abs(p.X-r.Right),top=Math.Abs(p.Y-r.Top),bottom=Math.Abs(p.Y-r.Bottom);
        RectEdges result=0;
        if(Math.Min(left,right)<=tolerance)result|=left<=right?RectEdges.Left:RectEdges.Right;
        if(Math.Min(top,bottom)<=tolerance)result|=top<=bottom?RectEdges.Top:RectEdges.Bottom;
        return result;
    }
    internal static Cursor CursorFor(RectEdges e)=>e switch
    {
        RectEdges.Left|RectEdges.Top or RectEdges.Right|RectEdges.Bottom=>Cursors.SizeNWSE,
        RectEdges.Right|RectEdges.Top or RectEdges.Left|RectEdges.Bottom=>Cursors.SizeNESW,
        RectEdges.Left or RectEdges.Right=>Cursors.SizeWE,RectEdges.Top or RectEdges.Bottom=>Cursors.SizeNS,_=>Cursors.SizeAll
    };
    internal static Rectangle FreeResize(Rectangle initial,Rectangle bounds,Point delta,RectEdges edges)
    {
        int l=initial.Left,r=initial.Right,t=initial.Top,b=initial.Bottom;
        if(edges.HasFlag(RectEdges.Left))l=Math.Clamp(initial.Left+delta.X,bounds.Left,Math.Max(bounds.Left,r-8));
        if(edges.HasFlag(RectEdges.Right))r=Math.Clamp(initial.Right+delta.X,Math.Min(bounds.Right,l+8),bounds.Right);
        if(edges.HasFlag(RectEdges.Top))t=Math.Clamp(initial.Top+delta.Y,bounds.Top,Math.Max(bounds.Top,b-8));
        if(edges.HasFlag(RectEdges.Bottom))b=Math.Clamp(initial.Bottom+delta.Y,Math.Min(bounds.Bottom,t+8),bounds.Bottom);
        return Rectangle.FromLTRB(l,t,r,b);
    }
    internal static Rectangle AspectResize(Rectangle initial,Rectangle bounds,Point delta,RectEdges edges,double aspect)
    {
        bool left=edges.HasFlag(RectEdges.Left),right=edges.HasFlag(RectEdges.Right),top=edges.HasFlag(RectEdges.Top),bottom=edges.HasFlag(RectEdges.Bottom);
        double dw=left?-delta.X:delta.X,dh=top?-delta.Y:delta.Y;
        double width=(left||right)?initial.Width+dw:(initial.Height+dh)*aspect;
        if((left||right)&&(top||bottom)&&Math.Abs(dh/initial.Height)>Math.Abs(dw/initial.Width))width=(initial.Height+dh)*aspect;
        double cx=initial.Left+initial.Width/2.0,cy=initial.Top+initial.Height/2.0;
        double maxW=left?initial.Right-bounds.Left:right?bounds.Right-initial.Left:2*Math.Min(cx-bounds.Left,bounds.Right-cx);
        double maxH=top?initial.Bottom-bounds.Top:bottom?bounds.Bottom-initial.Top:2*Math.Min(cy-bounds.Top,bounds.Bottom-cy);
        double limit=Math.Max(1,Math.Min(maxW,maxH*aspect));width=Math.Clamp(width,Math.Min(8,limit),limit);double height=width/aspect;
        double x=left?initial.Right-width:right?initial.Left:cx-width/2,y=top?initial.Bottom-height:bottom?initial.Top:cy-height/2;
        return new Rectangle((int)Math.Round(x),(int)Math.Round(y),Math.Max(1,(int)Math.Round(width)),Math.Max(1,(int)Math.Round(height)));
    }
}
