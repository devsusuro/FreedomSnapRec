using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;

internal enum DrawingTool{Pointer,Move,Pencil,Brush,Line,Arrow,Rectangle,Ellipse,Number,Text,Eraser,Undo,Clear,Color,Width,Transparency,StrokeEraser,Redo}
internal sealed record DrawingStyle(int Color,int Width=4,int Transparency=0,int FontSize=24,string FontFamily="Arial",FontStyle FontStyle=FontStyle.Regular,bool Dashed=false,int TextBackground=-1,int BackgroundTransparency=100,int OutlineWidth=0,int OutlineColor=-256,int ShadowOffset=0,int ShadowColor=-16777216,int ShadowTransparency=50);
internal sealed record DrawingCut(PointF[] Points,int Width)
{
    internal RectangleF? Clip{get;init;}
}
internal sealed record DrawingItem(DrawingTool Tool,PointF[] Points,DrawingStyle Style,string Text="",int Number=0,int NumberSize=36,int NumberFill=-256,int NumberText=-16777216,int NumberBorder=0,bool NumberTransparent=false,int NumberBackgroundTransparency=50,int NumberTextTransparency=0,bool NumberShowBorder=true,int NumberBorderColor=-16777216,DrawingCut[]? Cuts=null)
{
    internal RectangleF? Clip{get;init;}
    internal DrawingItem Move(float dx,float dy)
    {
        RectangleF? Offset(RectangleF? clip)=>clip is { } r?new RectangleF(r.X+dx,r.Y+dy,r.Width,r.Height):null;
        PointF[] MovePoints(PointF[] points)=>points.Select(p=>new PointF(p.X+dx,p.Y+dy)).ToArray();
        return this with{Points=MovePoints(Points),Clip=Offset(Clip),Cuts=Cuts?.Select(c=>c with{Points=MovePoints(c.Points),Clip=Offset(c.Clip)}).ToArray()};
    }
}
internal sealed record DrawingSnapshot(long Version,bool Enabled,DrawingItem[] Items,int PreviewIndex=-1)
{
    internal long Timestamp{get;init;}
}

// UI edits publish immutable snapshots. Recording threads never touch controls or
// mutable point lists; preview edits are one undo operation when committed.
internal sealed class DrawingDocument
{
    DrawingSnapshot state=new(0,false,[]);DrawingItem[] items=[];
    DrawingItem[]? boundedItems;
    Size boundedCanvas;
    RectangleF[] eraseBounds=[];
    readonly Stack<DrawingItem[]> undo=new(),redo=new();
    internal bool CanUndo=>undo.Count>0;internal bool CanRedo=>redo.Count>0;bool enabled;long version;
    internal bool CanAddItem=>items.Length<200;
    internal DrawingSnapshot Snapshot=>Volatile.Read(ref state);
    internal event Action? Changed;
    void Publish(DrawingItem[] visible,int previewIndex=-1)
    {
        bool wasVisible=state.Enabled&&state.Items.Length>0;
        bool isVisible=enabled&&visible.Length>0;
        bool changed=wasVisible!=isVisible||isVisible&&!ReferenceEquals(visible,state.Items);
        long timestamp=changed?Stopwatch.GetTimestamp():state.Timestamp;
        Volatile.Write(ref state,new(++version,enabled,visible,previewIndex){Timestamp=timestamp});
        Changed?.Invoke();
    }
    internal void SetEnabled(bool value){if(enabled==value)return;enabled=value;Publish(items);}
    internal void Preview(DrawingItem? item,int replace=-1)
    {
        if(item is null){Publish(items);return;}
        if(replace>=0&&replace<items.Length){var copy=(DrawingItem[])items.Clone();copy[replace]=item;Publish(copy,replace);}else Publish(items.Append(item).ToArray(),items.Length);
    }
    void Remember(){redo.Clear();PushUndo();}
    void PushUndo(){if(undo.Count>=64){var keep=undo.Take(63).Reverse().ToArray();undo.Clear();foreach(var value in keep)undo.Push(value);}undo.Push(items);}
    internal void Commit(DrawingItem item,int replace=-1)
    {
        if(!TryCommit(item,replace))throw new InvalidOperationException(L.T("draw.limit"));
    }
    internal bool TryCommit(DrawingItem item,int replace=-1)
    {
        if(replace>=items.Length||replace<0&&!CanAddItem)return false;
        Remember();if(replace>=0&&replace<items.Length){items=(DrawingItem[])items.Clone();items[replace]=item;}else items=items.Append(item).ToArray();Publish(items);
        return true;
    }
    internal void Delete(int index){if(index<0||index>=items.Length)return;Remember();items=items.Where((_,i)=>i!=index).ToArray();Publish(items);}
    internal void Clear(){if(items.Length==0)return;Remember();items=[];Publish(items);}
    DrawingItem[] Erased(ReadOnlySpan<PointF> points,int width,Size canvas,RectangleF? clip)
    {
        if(points.IsEmpty||items.Length==0)return items;
        var left=points[0].X;var top=points[0].Y;var right=left;var bottom=top;
        foreach(var point in points)
        {
            left=Math.Min(left,point.X);top=Math.Min(top,point.Y);
            right=Math.Max(right,point.X);bottom=Math.Max(bottom,point.Y);
        }
        float padding=width/2f+2;
        var sweep=RectangleF.FromLTRB(left*canvas.Width-padding,top*canvas.Height-padding,right*canvas.Width+padding,bottom*canvas.Height+padding);
        if(clip is { } viewport)sweep=RectangleF.Intersect(sweep,DrawingEffects.PixelClip(viewport,canvas));
        if(sweep.Width<=0||sweep.Height<=0)return items;

        if(!ReferenceEquals(boundedItems,items)||boundedCanvas!=canvas)
        {
            using var boundsBitmap=new Bitmap(1,1);using var boundsGraphics=Graphics.FromImage(boundsBitmap);
            eraseBounds=new RectangleF[items.Length];
            for(int i=0;i<items.Length;i++)
            {
                using var shape=DrawingGraphics.Shape(items[i],canvas);
                eraseBounds[i]=shape.GetBounds(boundsGraphics);
            }
            boundedItems=items;boundedCanvas=canvas;
        }
        int first=0;
        while(first<eraseBounds.Length&&!sweep.IntersectsWith(eraseBounds[first]))first++;
        if(first==eraseBounds.Length)return items;

        var cut=new DrawingCut(points.ToArray(),width){Clip=clip};
        using var area=DrawingEffects.CutRegion(cut,canvas);using var bitmap=new Bitmap(1,1);using var g=Graphics.FromImage(bitmap);
        DrawingItem[]? next=null;
        for(int i=first;i<items.Length;i++)
        {
            if(!sweep.IntersectsWith(eraseBounds[i]))continue;
            var item=items[i];
            using var visible=DrawingGraphics.Shape(item,canvas);
            visible.Intersect(area);
            if(visible.IsEmpty(g))continue;
            next??=(DrawingItem[])items.Clone();
            next[i]=item with{Cuts=(item.Cuts??[]).Append(cut).ToArray()};
        }
        return next??items;
    }
    internal void PreviewErase(PointF[] points,int width,Size canvas)=>PreviewEraseStroke(points,width,canvas,null);
    internal void CommitErase(PointF[] points,int width,Size canvas)=>CommitEraseStroke(points,width,canvas,null);
    internal void PreviewEraseStroke(ReadOnlySpan<PointF> points,int width,Size canvas,RectangleF? clip)
    {
        var next=Erased(points,width,canvas,clip);
        if(!ReferenceEquals(next,state.Items)||state.PreviewIndex!=-1)Publish(next);
    }
    internal void CommitEraseStroke(ReadOnlySpan<PointF> points,int width,Size canvas,RectangleF? clip)
    {
        var next=Erased(points,width,canvas,clip);
        if(!ReferenceEquals(next,items)){Remember();items=next;}
        if(!ReferenceEquals(items,state.Items)||state.PreviewIndex!=-1)Publish(items);
    }
    internal void Undo(){if(undo.TryPop(out var previous)){redo.Push(items);items=previous;Publish(items);}}
    internal void Redo(){if(redo.TryPop(out var next)){PushUndo();items=next;Publish(items);}}
}

internal static class DrawingGraphics
{
    internal static GraphicsPath Path(DrawingItem item,Size size)
    {
        var path=new GraphicsPath();var points=item.Points.Select(p=>new PointF(p.X*size.Width,p.Y*size.Height)).ToArray();if(points.Length==0)return path;
        var a=points[0];var b=points[^1];var box=RectangleF.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
        switch(item.Tool)
        {
            case DrawingTool.Rectangle:path.AddRectangle(new RectangleF(box.X,box.Y,Math.Max(1,box.Width),Math.Max(1,box.Height)));break;
            case DrawingTool.Ellipse:path.AddEllipse(box.X,box.Y,Math.Max(1,box.Width),Math.Max(1,box.Height));break;
            case DrawingTool.Number:path.AddEllipse(a.X-item.NumberSize/2f,a.Y-item.NumberSize/2f,item.NumberSize,item.NumberSize);break;
            case DrawingTool.Text:
                AddText(path,item,a);break;
            case DrawingTool.Arrow:
                path.AddLine(a,b);double angle=Math.Atan2(b.Y-a.Y,b.X-a.X);float length=Math.Max(10,item.Style.Width*4);
                path.StartFigure();path.AddLine(new(b.X-length*(float)Math.Cos(angle-.5),b.Y-length*(float)Math.Sin(angle-.5)),b);path.AddLine(b,new(b.X-length*(float)Math.Cos(angle+.5),b.Y-length*(float)Math.Sin(angle+.5)));break;
            default:
                if(points.Length==1||points.All(p=>p==a)){float r=item.Style.Width/2f;path.AddEllipse(a.X-r,a.Y-r,Math.Max(1,item.Style.Width),Math.Max(1,item.Style.Width));}
                else path.AddLines(item.Tool is DrawingTool.Pencil or DrawingTool.Brush?points:[a,b]);break;
        }
        return path;
    }
    static void AddText(GraphicsPath path,DrawingItem item,PointF origin)
    {
        using var family=Family(item.Style.FontFamily);using var format=(StringFormat)StringFormat.GenericTypographic.Clone();var face=item.Style.FontStyle&(FontStyle.Bold|FontStyle.Italic);float em=item.Style.FontSize*96f/72;
        path.AddString(item.Text,family,(int)face,em,origin,format);
        if((item.Style.FontStyle&(FontStyle.Underline|FontStyle.Strikeout))==0)return;
        using var bitmap=new Bitmap(1,1);using var g=Graphics.FromImage(bitmap);using var font=new Font(family,em,face,GraphicsUnit.Pixel);
        float ascent=em*family.GetCellAscent(face)/family.GetEmHeight(face),line=em*family.GetLineSpacing(face)/family.GetEmHeight(face),thickness=Math.Max(1,em/18);
        int i=0;foreach(string text in item.Text.Split('\n')){if(text.Length>0){float width=g.MeasureString(text,font,PointF.Empty,format).Width;if(item.Style.FontStyle.HasFlag(FontStyle.Underline))path.AddRectangle(new RectangleF(origin.X,origin.Y+i*line+ascent+em*.08f,width,thickness));if(item.Style.FontStyle.HasFlag(FontStyle.Strikeout))path.AddRectangle(new RectangleF(origin.X,origin.Y+i*line+ascent*.65f,width,thickness));}i++;}
    }
    static FontFamily Family(string name){try{return new(name);}catch{return new("Arial");}}
    internal static GraphicsPath NumberTextPath(DrawingItem item,Size size)
    {
        var path=new GraphicsPath();using var family=Family("Arial");using var format=(StringFormat)StringFormat.GenericTypographic.Clone();path.AddString(item.Number.ToString(),family,(int)FontStyle.Bold,item.NumberSize*.6f,PointF.Empty,format);
        var box=path.GetBounds();float scale=Math.Min(1,item.NumberSize*.75f/Math.Max(1,box.Width));var center=new PointF(item.Points[0].X*size.Width,item.Points[0].Y*size.Height);
        using var transform=new Matrix(scale,0,0,scale,center.X-(box.Left+box.Width/2)*scale,center.Y-(box.Top+box.Height/2)*scale);path.Transform(transform);return path;
    }
    internal static Region Shape(DrawingItem item,Size size)
    {var region=ShapeCore(item,size);DrawingEffects.ApplyVisibility(region,item,size);return region;}
    static Region ShapeCore(DrawingItem item,Size size)
    {
        using var path=Path(item,size);if(item.Tool==DrawingTool.Text)return DrawingEffects.TextRegion(item,path);var region=new Region();region.MakeEmpty();
        bool dot=item.Points.Length==1||item.Points.All(p=>p==item.Points[0]);
        if(item.Tool==DrawingTool.Text||item.Tool==DrawingTool.Number&&!item.NumberTransparent||dot&&item.Tool!=DrawingTool.Number)region.Union(path);
        if(item.Tool is not (DrawingTool.Text or DrawingTool.Number)&&!dot)
        {using var wide=(GraphicsPath)path.Clone();using var pen=Pen(item);if(path.PointCount>0)wide.Widen(pen);region.Union(wide);}
        else if(item.Tool==DrawingTool.Number&&item.NumberShowBorder&&item.NumberBorder>0){using var wide=(GraphicsPath)path.Clone();using var border=new Pen(Color.Black,item.NumberBorder);wide.Widen(border);region.Union(wide);}
        if(item.Tool==DrawingTool.Number){using var text=NumberTextPath(item,size);region.Union(text);}
        return region;
    }
    internal static Pen Pen(DrawingItem item)=>new(Color.FromArgb(item.Style.Color),item.Style.Width){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round,DashStyle=item.Style.Dashed&&DrawingEffects.SupportsDash(item.Tool)?DashStyle.Dash:DashStyle.Solid};
    internal static void Paint(Graphics g,DrawingItem item,Size size,bool alpha=true,bool smooth=true)
    {
        var state=g.Save();try{DrawingEffects.ApplyVisibility(g,item,size);PaintCore(g,item,size,alpha,smooth);}finally{g.Restore(state);}
    }
    static void PaintCore(Graphics g,DrawingItem item,Size size,bool alpha,bool smooth)
    {
        using var path=Path(item,size);g.SmoothingMode=smooth?SmoothingMode.AntiAlias:SmoothingMode.None;
        int opacity=alpha?(100-item.Style.Transparency)*255/100:255;
        Color Ink(int rgb)=>Color.FromArgb(opacity,Color.FromArgb(rgb));
        if(item.Tool==DrawingTool.Text)DrawingEffects.PaintText(g,item,path,alpha);
        else if(item.Tool==DrawingTool.Number)
        {
            if(!item.NumberTransparent){using var brush=new SolidBrush(Color.FromArgb(alpha?(100-item.NumberBackgroundTransparency)*255/100:255,Color.FromArgb(item.NumberFill)));g.FillPath(brush,path);}if(item.NumberShowBorder&&item.NumberBorder>0){using var pen=new Pen(Color.FromArgb(alpha?(100-item.NumberTextTransparency)*255/100:255,Color.FromArgb(item.NumberBorderColor)),item.NumberBorder);g.DrawPath(pen,path);}
            using var number=NumberTextPath(item,size);using var ink=new SolidBrush(Color.FromArgb(alpha?(100-item.NumberTextTransparency)*255/100:255,Color.FromArgb(item.NumberText)));g.FillPath(ink,number);
        }
        else
        {
            using var pen=Pen(item);pen.Color=Ink(item.Style.Color);
            if(item.Points.Length==1||item.Points.All(p=>p==item.Points[0])){using var brush=new SolidBrush(pen.Color);g.FillPath(brush,path);}else g.DrawPath(pen,path);
        }
    }
    static bool CutMayContain(DrawingCut cut,Size size,Point p)
    {
        if(cut.Points.Length==0||cut.Clip is { } clip&&!DrawingEffects.PixelClip(clip,size).Contains(p))return false;
        // Keep a margin for the integer region that GDI+ produces from the swept square.
        float padding=cut.Width/2f+2;
        var last=cut.Points[0];
        foreach(var next in cut.Points)
        {
            if(p.X>=Math.Min(last.X,next.X)*size.Width-padding&&p.X<=Math.Max(last.X,next.X)*size.Width+padding&&
               p.Y>=Math.Min(last.Y,next.Y)*size.Height-padding&&p.Y<=Math.Max(last.Y,next.Y)*size.Height+padding)return true;
            last=next;
        }
        return false;
    }
    internal static int Hit(DrawingSnapshot snapshot,Size size,Point p)
    {
        for(int i=snapshot.Items.Length-1;i>=0;i--)
        {
            var item=snapshot.Items[i];
            if(item.Clip is { } clip&&!DrawingEffects.PixelClip(clip,size).Contains(p))continue;
            using var path=Path(item,size);using var pen=new Pen(Color.Black,Math.Max(8,item.Style.Width+6));
            if(!path.IsOutlineVisible(p,pen)&&!(item.Tool is DrawingTool.Text or DrawingTool.Number&&path.GetBounds().Contains(p)))continue;
            bool erased=false;
            if(item.Cuts is not null)foreach(var cut in item.Cuts)
            {
                if(!CutMayContain(cut,size,p))continue;
                using var mask=DrawingEffects.CutRegion(cut,size);
                if(mask.IsVisible(p)){erased=true;break;}
            }
            if(!erased)return i;
        }
        return -1;
    }
}

internal sealed class DrawingFrameRenderer:IDisposable
{
    DrawingSnapshot? previous;Size size;byte[] pixels=[];Rectangle inkBounds;Bitmap? bitmap;
    Rectangle[] itemBounds=[],tiles=[];const int Tile=128;
    static Rectangle Union(Rectangle a,Rectangle b)=>a.IsEmpty?b:b.IsEmpty?a:Rectangle.Union(a,b);
    bool Prepare(Size canvas,DrawingSnapshot snapshot)
    {
        if(!snapshot.Enabled||snapshot.Items.Length==0)return false;
        if(previous?.Version!=snapshot.Version||size!=canvas)
        {
            bool fresh=bitmap is null||size!=canvas;var whole=new Rectangle(Point.Empty,canvas);
            if(fresh){bitmap?.Dispose();bitmap=new Bitmap(canvas.Width,canvas.Height,PixelFormat.Format32bppArgb);bitmap.SetResolution(96,96);pixels=new byte[canvas.Width*canvas.Height*4];tiles=new Rectangle[((canvas.Width+Tile-1)/Tile)*((canvas.Height+Tile-1)/Tile)];}
            var bounds=new Rectangle[snapshot.Items.Length];Rectangle dirty=fresh?whole:Rectangle.Empty;
            using(var g=Graphics.FromImage(bitmap!))
            {
                for(int i=0;i<bounds.Length;i++)
                {
                    bool same=!fresh&&previous is not null&&i<previous.Items.Length&&ReferenceEquals(previous.Items[i],snapshot.Items[i]);
                    if(same)bounds[i]=itemBounds[i];
                    else
                    {
                        // Region includes pen caps, arrowheads, text background/outline/shadow and eraser cuts.
                        using var region=DrawingGraphics.Shape(snapshot.Items[i],canvas);var box=region.GetBounds(g);
                        if(box.Width>0&&box.Height>0){var r=Rectangle.Ceiling(box);r.Inflate(4,4);bounds[i]=Rectangle.Intersect(whole,r);}
                        dirty=Union(dirty,bounds[i]);if(!fresh&&i<itemBounds.Length)dirty=Union(dirty,itemBounds[i]);
                    }
                }
                if(!fresh)for(int i=bounds.Length;i<itemBounds.Length;i++)dirty=Union(dirty,itemBounds[i]);
                if(!dirty.IsEmpty)
                {
                    g.SetClip(dirty);g.CompositingMode=CompositingMode.SourceCopy;
                    using(var clear=new SolidBrush(Color.Transparent))g.FillRectangle(clear,dirty);
                    g.CompositingMode=CompositingMode.SourceOver;
                    for(int i=0;i<snapshot.Items.Length;i++)if(bounds[i].IntersectsWith(dirty))DrawingGraphics.Paint(g,snapshot.Items[i],canvas);
                }
            }
            if(!dirty.IsEmpty)
            {
                var data=bitmap!.LockBits(dirty,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                try{for(int row=0;row<dirty.Height;row++)Marshal.Copy(data.Scan0+row*data.Stride,pixels,((dirty.Y+row)*canvas.Width+dirty.X)*4,dirty.Width*4);}finally{bitmap.UnlockBits(data);}
                int cols=(canvas.Width+Tile-1)/Tile;
                for(int ty=dirty.Top/Tile;ty<=(dirty.Bottom-1)/Tile;ty++)for(int tx=dirty.Left/Tile;tx<=(dirty.Right-1)/Tile;tx++)
                {
                    int left=tx*Tile,top=ty*Tile,right=Math.Min(left+Tile,canvas.Width),bottom=Math.Min(top+Tile,canvas.Height),l=right,t=bottom,r=left,b=top;
                    for(int y=top;y<bottom;y++)for(int x=left;x<right;x++)if(pixels[(y*canvas.Width+x)*4+3]>0){l=Math.Min(l,x);t=Math.Min(t,y);r=Math.Max(r,x+1);b=Math.Max(b,y+1);}
                    tiles[ty*cols+tx]=r>l&&b>t?Rectangle.FromLTRB(l,t,r,b):Rectangle.Empty;
                }
                inkBounds=Rectangle.Empty;foreach(var tile in tiles)inkBounds=Union(inkBounds,tile);
            }
            size=canvas;previous=snapshot;itemBounds=bounds;
        }
        return true;
    }
    internal (byte[] Pixels,Rectangle Bounds)? GpuRaster(Size canvas,DrawingSnapshot snapshot)=>Prepare(canvas,snapshot)&&!inkBounds.IsEmpty?(pixels,inkBounds):null;
    internal void Composite(byte[] target,Size canvas,DrawingSnapshot snapshot)
    {
        if(!Prepare(canvas,snapshot))return;
        for(int y=inkBounds.Top;y<inkBounds.Bottom;y++)for(int x=inkBounds.Left;x<inkBounds.Right;x++)
        {int i=(y*canvas.Width+x)*4,a=pixels[i+3];if(a==0)continue;for(int c=0;c<3;c++)target[i+c]=(byte)((pixels[i+c]*a+target[i+c]*(255-a)+127)/255);}
    }
    internal void CompositeHdr(byte[] target,Size canvas,DrawingSnapshot snapshot,double whiteNits)
    {
        if(Prepare(canvas,snapshot))HdrLayerBlend.Raster(target,canvas,pixels,canvas,Point.Empty,whiteNits,sourceBounds:inkBounds);
    }
    public void Dispose(){bitmap?.Dispose();bitmap=null;pixels=[];previous=null;}
}
