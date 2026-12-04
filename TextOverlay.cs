using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace FreedomSnapRec;

public sealed record TextOverlayOptions(string Text="FreedomSnapRec",string FontFamily="Arial",int FontSize=24,bool Bold=false,int Color=-1,int OutlineColor=-16777216,int ShadowColor=-16777216,int Outline=2,int Shadow=3,int Transparency=0,float X=.05f,float Y=.05f)
{
    internal TextOverlayOptions Normalize()=>this with{Text=(Text??"")[..Math.Min(Text?.Length??0,4096)].ReplaceLineEndings("\n"),FontFamily=string.IsNullOrWhiteSpace(FontFamily)?"Arial":FontFamily,FontSize=Math.Clamp(FontSize,8,200),Outline=Math.Clamp(Outline,0,20),Shadow=Math.Clamp(Shadow,0,30),Transparency=Math.Clamp(Transparency,0,100),X=float.IsFinite(X)?Math.Clamp(X,0,1):.05f,Y=float.IsFinite(Y)?Math.Clamp(Y,0,1):.05f};
    internal static TextOverlayOptions Parse(string json){try{return (JsonSerializer.Deserialize<TextOverlayOptions>(json)??new()).Normalize();}catch{return new();}}
}
public interface ITextOverlayControl
{
    bool CanSetTextOverlay{get;}
    void SetTextOverlay(bool enabled);
}

// The raster is prepared once, then alpha blended into BGRA frames. Pixels outside
// the glyph raster are never converted or filtered (including lossless RGB output).
internal sealed class TextOverlayRenderer:IDisposable
{
    internal readonly TextOverlayOptions Options;
    internal readonly Bitmap Image;
    internal readonly Region Shape;
    readonly byte[] raster;
    internal TextOverlayRenderer(TextOverlayOptions options)
    {
        Options=options.Normalize();
        using var path=new GraphicsPath();using var format=(StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags|=StringFormatFlags.MeasureTrailingSpaces;
        FontFamily family;try{family=new FontFamily(Options.FontFamily);}catch{family=new FontFamily("Arial");}
        using(family){var style=Options.Bold?FontStyle.Bold:FontStyle.Regular;if(!family.IsStyleAvailable(style))style=FontStyle.Regular;if(Options.Text.Length>0)path.AddString(Options.Text.Replace("\r", ""),family,(int)style,Options.FontSize*96f/72,PointF.Empty,format);}
        var bounds=path.GetBounds();int padding=Options.Outline+2;
        using(var move=new Matrix()) {move.Translate(padding-bounds.Left,padding-bounds.Top);path.Transform(move);}
        int w=Math.Clamp((int)Math.Ceiling(bounds.Width)+padding*2+Options.Shadow,1,4096),h=Math.Clamp((int)Math.Ceiling(bounds.Height)+padding*2+Options.Shadow,1,4096);
        Image=new Bitmap(w,h,PixelFormat.Format32bppArgb);Image.SetResolution(96,96);
        Shape=new Region();Shape.MakeEmpty();Shape.Union(path);
        using var outline=(GraphicsPath)path.Clone();
        if(Options.Outline>0&&path.PointCount>0){using var pen=new Pen(System.Drawing.Color.Black,Options.Outline*2){LineJoin=LineJoin.Round};outline.Widen(pen);Shape.Union(outline);}
        using var shadow=Shape.Clone();shadow.Translate(Options.Shadow,Options.Shadow);if(Options.Shadow>0)Shape.Union(shadow);
        using(var g=Graphics.FromImage(Image))
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;g.CompositingMode=CompositingMode.SourceOver;
            if(Options.Shadow>0){using var b=new SolidBrush(System.Drawing.Color.FromArgb(Options.ShadowColor));g.FillRegion(b,shadow);}
            if(Options.Outline>0){using var b=new SolidBrush(System.Drawing.Color.FromArgb(Options.OutlineColor));g.FillPath(b,outline);}
            using var fill=new SolidBrush(System.Drawing.Color.FromArgb(Options.Color));g.FillPath(fill,path);
        }
        raster=new byte[w*h*4];var data=Image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);try{Marshal.Copy(data.Scan0,raster,0,raster.Length);}finally{Image.UnlockBits(data);}
    }
    internal Point Position(Size canvas)=>new((int)Math.Round(Math.Max(0,canvas.Width-Image.Width)*Options.X),(int)Math.Round(Math.Max(0,canvas.Height-Image.Height)*Options.Y));
    internal bool HasVisibleSdrPixels(Size canvas)
    {
        int opacity=100-Options.Transparency;
        if(opacity==0)return false;
        var position=Position(canvas);
        int width=Math.Min(Image.Width,canvas.Width-position.X);
        int height=Math.Min(Image.Height,canvas.Height-position.Y);
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
            if(raster[(y*Image.Width+x)*4+3]*opacity>=100)return true;
        return false;
    }
    internal byte[] Raster=>raster;
    internal byte[] CopyRaster()=>(byte[])raster.Clone();
    internal void Composite(byte[] bgra,Size canvas)
    {
        var p=Position(canvas);int opacity=100-Options.Transparency;
        for(int y=0;y<Image.Height&&y+p.Y<canvas.Height;y++)for(int x=0;x<Image.Width&&x+p.X<canvas.Width;x++)
        {
            int s=(y*Image.Width+x)*4,a=raster[s+3]*opacity/100;if(a==0)continue;int d=((y+p.Y)*canvas.Width+x+p.X)*4;
            for(int c=0;c<3;c++)bgra[d+c]=(byte)((raster[s+c]*a+bgra[d+c]*(255-a)+127)/255);
        }
    }
    internal void CompositeHdr(byte[] fp16,Size canvas,double whiteNits)
        =>HdrLayerBlend.Raster(fp16,canvas,raster,Image.Size,Position(canvas),whiteNits,(100-Options.Transparency)*255/100);
    public void Dispose(){Image.Dispose();Shape.Dispose();}
}
