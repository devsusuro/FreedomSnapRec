using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal sealed partial class FrozenSelectionForm
{
    bool painting;Region? nativePaintRegion;
    [DllImport("gdi32.dll")]static extern IntPtr CreateRectRgn(int left,int top,int right,int bottom);
    [DllImport("user32.dll")]static extern int GetUpdateRgn(IntPtr window,IntPtr region,bool erase);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr value);
    Region? ReadUpdateRegion()
    {
        IntPtr region=CreateRectRgn(0,0,0,0);if(region==IntPtr.Zero)return null;
        try{return GetUpdateRgn(Handle,region,false)>1?Region.FromHrgn(region):null;}finally{DeleteObject(region);}
    }
    protected override void OnPaintBackground(PaintEventArgs e){} // Every dirty pixel is restored from the immutable snapshot.
    protected override void OnPaint(PaintEventArgs e)
    {
        painting=true;
        try
        {
            var visual=pendingPreview??CurrentPreview();
            bool firstPaint=paintedPreview is null;if(firstPaint)StartupBenchmarks.Probe?.Invoke("picker-paint-start");
            if(infoImage is null||infoDirty||infoImage.Size!=visual.Panel.Size)
            {
                infoImage?.Dispose();infoPreview??=visual;infoImage=RenderInfo(infoPreview,visual.Panel.Size);infoDirty=false;
            }
            if(firstPaint)StartupBenchmarks.Probe?.Invoke("picker-info-ready");
            using var lines=new Region();lines.MakeEmpty();AddDamage(lines,visual);
            using var matrix=new Matrix();var lineRects=lines.GetRegionScans(matrix).Select(Rectangle.Ceiling).ToArray();
            using var damage=nativePaintRegion is null?e.Graphics.Clip:nativePaintRegion.Clone();damage.Intersect(ClientRectangle);damage.Intersect(e.ClipRectangle);
            if(paintedPreview is null)
            {
                // One direct background copy for the first frame; tiling a whole
                // UHD/multi-monitor desktop delays the first accepted click.
                var background=desktop.BackgroundCopy;IntPtr target=e.Graphics.GetHdc();
                try{background.Copy(target,Point.Empty,ClientRectangle);}finally{e.Graphics.ReleaseHdc(target);}
                using var overlay=lines.Clone();overlay.Union(visual.Panel);damage.Intersect(overlay);
            }
            paintBuffers.Paint(e.Graphics,damage,(g,part)=>
            {
                var background=desktop.BackgroundCopy;if(firstPaint){StartupBenchmarks.Probe?.Invoke("picker-background-copy-ready");firstPaint=false;}IntPtr dc=g.GetHdc();
                try
                {
                    background.Copy(dc,Point.Empty,part);
                    foreach(var line in lineRects)
                    {
                        var piece=Rectangle.Intersect(part,line);if(piece.IsEmpty)continue;
                        desktop.CopyContrast(dc,new Point(piece.X-part.X,piece.Y-part.Y),piece);
                    }
                }
                finally{g.ReleaseHdc(dc);}
                var panelPart=Rectangle.Intersect(part,visual.Panel);
                if(!panelPart.IsEmpty)g.DrawImage(infoImage,panelPart,new Rectangle(panelPart.X-visual.Panel.X,panelPart.Y-visual.Panel.Y,panelPart.Width,panelPart.Height),GraphicsUnit.Pixel);
            });
            paintedPreview=visual;base.OnPaint(e);
        }
        finally{painting=false;}
    }
    internal string InfoHelp(bool lockX,bool lockY)=>L.T("picker.locks",settings.CaptureLockXKey,lockX?"ON":"OFF",settings.CaptureLockYKey,lockY?"ON":"OFF")+"\n"+L.T(windows==null?"picker.instructions":"picker.clientInstructions")+"\n"+L.T("picker.copyHint",settings.CaptureCopyKey);
    static string InfoCoordinates(Point point)=>$"X: {point.X}  Y: {point.Y}";
    internal static string InfoPosition(Point point,Size selection)
        =>selection.IsEmpty?InfoCoordinates(point):InfoCoordinates(point)+L.T("picker.selectionSize",selection.Width,selection.Height);
    Size MeasureInfoSize()
    {
        var help=InfoHelp(false,false).Split('\n');
        int Measure(string text)=>TextRenderer.MeasureText(text,selectionBoldFont,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding).Width;
        var bounds=desktop.Bounds;
        int positionWidth=new[]{bounds.Location,new Point(bounds.Right-1,bounds.Top),new Point(bounds.Left,bounds.Bottom-1),new Point(bounds.Right-1,bounds.Bottom-1)}
            .Max(point=>Measure(InfoPosition(point,bounds.Size)));
        int textWidth=Math.Max(positionWidth,help.Max(Measure));
        int oldWidth=Math.Max(360,textWidth+20);
        int helpWidth=new[]{InfoHelp(false,false),InfoHelp(false,true),InfoHelp(true,false),InfoHelp(true,true)}
            .SelectMany(text=>text.Split('\n'))
            .Max(line=>TextRenderer.MeasureText(line,Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding).Width);
        int width=Math.Max(Math.Max(positionWidth,helpWidth)+16,oldWidth-Measure("가나다"));
        int textHeight=TextRenderer.MeasureText("HEX: #FFFFFF\n\n"+InfoHelp(false,false),Font,new Size(width-16,0),
            TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height;
        int height=Math.Max(148+Font.Height*2+textHeight,144+Font.Height*(4+help.Length)+12);
        return new Size(width,height);
    }
    Bitmap RenderInfo(PreviewState visual,Size size)
    {
        var image=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppRgb);using var g=Graphics.FromImage(image);g.Clear(Color.WhiteSmoke);g.DrawRectangle(Pens.Black,0,0,size.Width-1,size.Height-1);
        int width=size.Width,height=size.Height,zoom=128;var dest=new Rectangle(8,8,zoom,zoom);int sourceX=visual.Pointer.X-desktop.Bounds.X-8,sourceY=visual.Pointer.Y-desktop.Bounds.Y-8;
        var saved=g.Save();g.SetClip(dest,CombineMode.Intersect);g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;
        g.DrawImage(desktop.Image,dest,new Rectangle(sourceX,sourceY,17,17),GraphicsUnit.Pixel);g.Restore(saved);g.DrawRectangle(Pens.Gray,dest);
        g.DrawLine(Pens.Red,dest.Left+zoom/2,dest.Top,dest.Left+zoom/2,dest.Bottom);g.DrawLine(Pens.Red,dest.Left,dest.Top+zoom/2,dest.Right,dest.Top+zoom/2);
        var color=desktop.ColorAt(visual.Pointer);using var swatch=new SolidBrush(color);var swatchBounds=new Rectangle(150,dest.Bottom-40,Math.Max(12,width-162),40);
        g.FillRectangle(swatch,swatchBounds);
        if(showBackgroundCropNotice)
            TextRenderer.DrawText(g,L.T("picker.backgroundCropNotice"),selectionBoldFont,
                Rectangle.FromLTRB(swatchBounds.Left,dest.Top,swatchBounds.Right,swatchBounds.Top),
                Color.Black,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
        const TextFormatFlags single=TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.PreserveGraphicsClipping;
        int x=8;
        void Part(string value,Font font)
        {
            TextRenderer.DrawText(g,value,font,new Point(x,144),Color.Black,single);
            x+=TextRenderer.MeasureText(g,value,font,Size.Empty,single).Width;
        }
        Part(InfoCoordinates(visual.Pointer),Font);
        if(!visual.Crosshair&&!visual.Selection.Size.IsEmpty)
        {
            string dimensions=L.T("picker.selectionSize",visual.Selection.Width,visual.Selection.Height);
            int offset=0;
            foreach(System.Text.RegularExpressions.Match number in System.Text.RegularExpressions.Regex.Matches(dimensions,@"\d+"))
            {
                Part(dimensions[offset..number.Index],Font);
                Part(number.Value,selectionBoldFont);
                offset=number.Index+number.Length;
            }
            Part(dimensions[offset..],Font);
        }
        int rgbX=8,rgbY=144+Font.Height;
        void DrawRgb(string value,Font font){TextRenderer.DrawText(g,value,font,new Point(rgbX,rgbY),Color.Black,single);rgbX+=TextRenderer.MeasureText(g,value,font,Size.Empty,single).Width;}
        DrawRgb("RGB: ",Font);DrawRgb(color.R.ToString(),selectionBoldFont);DrawRgb(", ",Font);DrawRgb(color.G.ToString(),selectionBoldFont);DrawRgb(", ",Font);DrawRgb(color.B.ToString(),selectionBoldFont);
        string text=$"HEX: #{color.R:X2}{color.G:X2}{color.B:X2}\n\n"+InfoHelp(visual.LockX,visual.LockY);
        TextRenderer.DrawText(g,text,Font,new Rectangle(8,144+Font.Height*2,width-16,height-148-Font.Height*2),Color.Black,TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.PreserveGraphicsClipping);return image;
    }
}
