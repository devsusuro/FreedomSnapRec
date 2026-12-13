using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace FreedomSnapRec;

public sealed record TextOverlayOptions(string Text="Freedom",string FontFamily="Arial",int FontSize=24,bool Bold=false,int Color=-1,int OutlineColor=-16777216,int ShadowColor=-16777216,int Outline=2,int Shadow=3,int Transparency=0,float X=.05f,float Y=.05f,int BackgroundColor=-16777216,int BackgroundTransparency=100)
{
    internal bool HasText=>Transparency<100&&!string.IsNullOrWhiteSpace(Text);
    internal bool HasBackground=>BackgroundTransparency<100&&!string.IsNullOrWhiteSpace(Text);
    internal bool HasVisibleLayers=>HasText||HasBackground;
    internal TextOverlayOptions Normalize()=>this with{Text=(Text??"")[..Math.Min(Text?.Length??0,4096)].ReplaceLineEndings("\n"),FontFamily=string.IsNullOrWhiteSpace(FontFamily)?"Arial":FontFamily,FontSize=Math.Clamp(FontSize,8,200),Outline=Math.Clamp(Outline,0,20),Shadow=Math.Clamp(Shadow,0,30),Transparency=Math.Clamp(Transparency,0,100),BackgroundTransparency=Math.Clamp(BackgroundTransparency,0,100),X=float.IsFinite(X)?Math.Clamp(X,0,1):.05f,Y=float.IsFinite(Y)?Math.Clamp(Y,0,1):.05f};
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
    internal TextOverlayOptions Options { get; private set; }
    internal readonly Bitmap Image;
    internal readonly Region Shape;
    byte[]? raster;
    readonly byte[]? backgroundBlend;
    byte[]? backgroundRaster;
    internal byte[]? BackgroundRaster
    {
        get
        {
            if(backgroundBlend is null)return null;
            if(backgroundRaster is not null)return backgroundRaster;
            var pixels=new byte[checked(Image.Width*Image.Height*4)];
            MemoryMarshal.Cast<byte,int>(pixels.AsSpan()).Fill(unchecked((int)0xff000000)|Options.BackgroundColor);
            return backgroundRaster=pixels;
        }
    }
    internal bool HasVisibleLayers=>Options.HasVisibleLayers;
    internal int BackgroundAlpha=>(100-Options.BackgroundTransparency)*255/100;
    internal TextOverlayRenderer(TextOverlayOptions options)
    {
        Options=options.Normalize();
        using var path=new GraphicsPath();using var format=(StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags|=StringFormatFlags.MeasureTrailingSpaces;
        FontFamily family;try{family=new FontFamily(Options.FontFamily);}catch{family=new FontFamily("Arial");}
        using(family){var style=Options.Bold?FontStyle.Bold:FontStyle.Regular;if(!family.IsStyleAvailable(style))style=FontStyle.Regular;if(Options.HasVisibleLayers)path.AddString(Options.Text.Replace("\r", ""),family,(int)style,Options.FontSize*96f/72,PointF.Empty,format);}
        var bounds=path.GetBounds();int padding=Options.Outline+2;
        using(var move=new Matrix()) {move.Translate(padding-bounds.Left,padding-bounds.Top);path.Transform(move);}
        int w=Math.Clamp((int)Math.Ceiling(bounds.Width)+padding*2+Options.Shadow,1,4096),h=Math.Clamp((int)Math.Ceiling(bounds.Height)+padding*2+Options.Shadow,1,4096);
        Image=new Bitmap(w,h,PixelFormat.Format32bppArgb);Image.SetResolution(96,96);
        if(Options.HasBackground)
        {
            var color=System.Drawing.Color.FromArgb(Options.BackgroundColor);
            int alpha=BackgroundAlpha;
            backgroundBlend=new byte[768];
            for(int i=0;i<256;i++)
            {
                int original=i*(255-alpha)+127;
                backgroundBlend[i]=(byte)((color.B*alpha+original)/255);
                backgroundBlend[256+i]=(byte)((color.G*alpha+original)/255);
                backgroundBlend[512+i]=(byte)((color.R*alpha+original)/255);
            }
        }
        Shape=new Region();Shape.MakeEmpty();
        if(!Options.HasText)return;
        Shape.Union(path);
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
    internal void SetPosition(float x,float y)=>Options=Options with{X=x,Y=y};
    internal Point Position(Size canvas)=>new((int)Math.Round(Math.Max(0,canvas.Width-Image.Width)*Options.X),(int)Math.Round(Math.Max(0,canvas.Height-Image.Height)*Options.Y));
    internal bool HasVisibleSdrPixels(Size canvas)
    {
        if(backgroundBlend is not null)return canvas.Width>0&&canvas.Height>0;
        if(!Options.HasText)return false;
        int opacity=100-Options.Transparency;
        var position=Position(canvas);
        int width=Math.Min(Image.Width,canvas.Width-position.X);
        int height=Math.Min(Image.Height,canvas.Height-position.Y);
        int stride=Image.Width*4;
        var pixels=Raster;
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
            if(pixels[y*stride+x*4+3]*opacity>=100)return true;
        return false;
    }
    internal byte[] Raster=>raster??=CreateEmptyRaster();
    internal byte[] CopyRaster()=>raster is {} pixels?(byte[])pixels.Clone():CreateEmptyRaster();
    byte[] CreateEmptyRaster()=>new byte[checked(Image.Width*Image.Height*4)];
    internal void Composite(byte[] bgra,Size canvas)
    {
        if(backgroundBlend is {} lookup)BlendSolidBackground(bgra,canvas,lookup);
        if(Options.HasText)BlendSdr(bgra,canvas,Raster,100-Options.Transparency);
    }
    void BlendSolidBackground(byte[] frame,Size canvas,byte[] lookup)
    {
        var position=Position(canvas);
        int width=Math.Min(Image.Width,canvas.Width-position.X);
        int height=Math.Min(Image.Height,canvas.Height-position.Y);
        for(int y=0;y<height;y++)
        {
            int start=((position.Y+y)*canvas.Width+position.X)*4;
            int end=start+width*4;
            for(int i=start;i<end;i+=4)
            {
                frame[i]=lookup[frame[i]];
                frame[i+1]=lookup[256+frame[i+1]];
                frame[i+2]=lookup[512+frame[i+2]];
            }
        }
    }
    void BlendSdr(byte[] bgra,Size canvas,byte[] pixels,int opacity)
    {
        var p=Position(canvas);
        int stride=Image.Width,width=Math.Min(stride,canvas.Width-p.X),height=Math.Min(Image.Height,canvas.Height-p.Y);
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            int s=(y*stride+x)*4,a=pixels[s+3]*opacity/100;if(a==0)continue;int d=((y+p.Y)*canvas.Width+x+p.X)*4;
            for(int c=0;c<3;c++)bgra[d+c]=(byte)((pixels[s+c]*a+bgra[d+c]*(255-a)+127)/255);
        }
    }
    internal void CompositeHdr(byte[] fp16,Size canvas,double whiteNits)
    {
        if(BackgroundRaster is {} background)HdrLayerBlend.Raster(fp16,canvas,background,Image.Size,Position(canvas),whiteNits,BackgroundAlpha);
        if(Options.HasText)HdrLayerBlend.Raster(fp16,canvas,Raster,Image.Size,Position(canvas),whiteNits,(100-Options.Transparency)*255/100);
    }
    internal void DrawPreview(Graphics graphics,Rectangle bounds)
    {
        if(Options.HasBackground)
        {
            using var brush=new SolidBrush(System.Drawing.Color.FromArgb(BackgroundAlpha,System.Drawing.Color.FromArgb(Options.BackgroundColor)));
            graphics.FillRectangle(brush,bounds);
        }
        if(!Options.HasText)return;
        using var attributes=new ImageAttributes();
        attributes.SetColorMatrix(new ColorMatrix{Matrix33=(100-Options.Transparency)/100f});
        graphics.DrawImage(Image,bounds,0,0,Image.Width,Image.Height,GraphicsUnit.Pixel,attributes);
    }
    public void Dispose(){Image.Dispose();Shape.Dispose();}
}
