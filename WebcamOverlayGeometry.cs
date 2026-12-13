namespace FreedomSnapRec;
internal static class WebcamOverlayGeometry
{
    internal static float PositionRatio(int position,int origin,int available)=>available==0?0:Math.Clamp((float)(position-origin)/available,0,1);
    internal static Rectangle Resize(Rectangle initial,Rectangle scene,Size fit,Point delta,RectEdges edge,bool keepAspect)
    {
        bool left=edge.HasFlag(RectEdges.Left),right=edge.HasFlag(RectEdges.Right),top=edge.HasFlag(RectEdges.Top),bottom=edge.HasFlag(RectEdges.Bottom);
        double dw=left?-delta.X:delta.X,dh=top?-delta.Y:delta.Y;
        double w=initial.Width,h=initial.Height;
        if(keepAspect)
        {
            double scale=(left||right)?(initial.Width+dw)/fit.Width:(initial.Height+dh)/fit.Height;
            if((left||right)&&(top||bottom)&&Math.Abs(dh/initial.Height)>Math.Abs(dw/initial.Width))scale=(initial.Height+dh)/fit.Height;
            scale=Math.Clamp(scale,.05,1.5);w=fit.Width*scale;h=fit.Height*scale;
        }
        else
        {
            if(left||right)w=Math.Clamp(initial.Width+dw,Math.Max(1,fit.Width*.05),fit.Width*1.5);
            if(top||bottom)h=Math.Clamp(initial.Height+dh,Math.Max(1,fit.Height*.05),fit.Height*1.5);
        }
        // Pin an adjacent scene edge instead of expanding the other axis around its center.
        double x=left?initial.Right-w:right?initial.Left:Math.Abs(initial.Right-scene.Right)<=2?initial.Right-w:Math.Abs(initial.Left-scene.Left)<=2?initial.Left:initial.Left+(initial.Width-w)/2;
        double y=top?initial.Bottom-h:bottom?initial.Top:Math.Abs(initial.Bottom-scene.Bottom)<=2?initial.Bottom-h:Math.Abs(initial.Top-scene.Top)<=2?initial.Top:initial.Top+(initial.Height-h)/2;
        int width=Math.Max(1,(int)Math.Round(w)),height=Math.Max(1,(int)Math.Round(h));
        int minX=Math.Min(scene.Left,scene.Right-width),maxX=Math.Max(scene.Left,scene.Right-width),minY=Math.Min(scene.Top,scene.Bottom-height),maxY=Math.Max(scene.Top,scene.Bottom-height);
        return new Rectangle(Math.Clamp((int)Math.Round(x),minX,maxX),Math.Clamp((int)Math.Round(y),minY,maxY),width,height);
    }
}
