using System.Runtime.InteropServices;
namespace FreedomSnapRec;
// Straight-alpha sRGB layers over linear scRGB. The desktop itself is never
// converted to 8-bit, clipped or tone-mapped by the overlay compositor.
internal static class HdrLayerBlend
{
    static readonly float[] linear=Enumerable.Range(0,256).Select(i=>{double x=i/255.0;return(float)(x<=.04045?x/12.92:Math.Pow((x+.055)/1.055,2.4));}).ToArray();
    internal static float Linear(byte value)=>linear[value];
    internal static float White(double nits)
    {if(!double.IsFinite(nits)||nits<=0||nits>10000)throw new ArgumentOutOfRangeException(nameof(nits));return(float)(nits/80);}
    internal static void OpaqueTable(Span<Half> table,double whiteNits)
    {
        float white=White(whiteNits);
        for(int i=0;i<256;i++)table[i]=(Half)(linear[i]*white);
    }
    // The webcam raster is opaque and already clipped to the recording area.
    internal static void OpaqueRaster(byte[] target,int canvasWidth,byte[] bgra,Rectangle area,ReadOnlySpan<Half> table)
    {
        var output=MemoryMarshal.Cast<byte,Half>(target.AsSpan());
        int inIndex=0;
        for(int y=area.Top;y<area.Bottom;y++)
        {
            int row=(y*canvasWidth+area.Left)*4;
            var pixels=output.Slice(row,area.Width*4);
            for(int x=0;x<pixels.Length;x+=4,inIndex+=4)
            {
                pixels[x]=table[bgra[inIndex+2]];
                pixels[x+1]=table[bgra[inIndex+1]];
                pixels[x+2]=table[bgra[inIndex]];
                pixels[x+3]=(Half)1;
            }
        }
    }
    internal static void Raster(byte[] target,Size canvas,byte[] bgra,Size image,Point position,double whiteNits,int opacity=255,Rectangle? sourceBounds=null)
    {
        if(canvas.Width<1||canvas.Height<1||image.Width<1||image.Height<1||target.Length!=checked(canvas.Width*canvas.Height*8)||bgra.Length!=checked(image.Width*image.Height*4)||opacity is <0 or >255)throw new ArgumentException("Invalid HDR layer.");
        float white=White(whiteNits);var bounds=Rectangle.Intersect(new Rectangle(Point.Empty,image),sourceBounds??new Rectangle(Point.Empty,image));
        bounds=Rectangle.Intersect(bounds,new Rectangle(-position.X,-position.Y,canvas.Width,canvas.Height));if(bounds.Width<=0||bounds.Height<=0||opacity==0)return;
        var pixels=MemoryMarshal.Cast<byte,Half>(target.AsSpan());
        for(int y=bounds.Top;y<bounds.Bottom;y++)for(int x=bounds.Left;x<bounds.Right;x++)
        {
            int from=(y*image.Width+x)*4,a=bgra[from+3]*opacity/255;if(a==0)continue;int to=((y+position.Y)*canvas.Width+x+position.X)*4;float alpha=a/255f;
            for(int c=0;c<3;c++)pixels[to+c]=(Half)(linear[bgra[from+2-c]]*white*alpha+(float)pixels[to+c]*(1-alpha));
            pixels[to+3]=(Half)1;
        }
    }
    internal static void CursorPair(byte[] target,Size canvas,byte[] black,byte[] white,Size image,Point position,double whiteNits)
    {
        if(target.Length!=checked(canvas.Width*canvas.Height*8)||black.Length!=checked(image.Width*image.Height*4)||white.Length!=black.Length)throw new ArgumentException("Invalid HDR cursor.");
        float reference=White(whiteNits);var pixels=MemoryMarshal.Cast<byte,Half>(target.AsSpan());var visible=Rectangle.Intersect(new Rectangle(position,image),new Rectangle(Point.Empty,canvas));
        for(int y=visible.Top;y<visible.Bottom;y++)for(int x=visible.Left;x<visible.Right;x++)
        {
            int from=((y-position.Y)*image.Width+x-position.X)*4,to=(y*canvas.Width+x)*4;
            // Two opaque backgrounds recover alpha, including old monochrome
            // invert cursors which have no usable alpha channel of their own.
            int delta=(white[from]-black[from]+white[from+1]-black[from+1]+white[from+2]-black[from+2])/3;
            if(delta>=255)continue;
            if(delta<0){float amount=Math.Clamp(-delta/255f,0,1);for(int c=0;c<3;c++){float background=(float)pixels[to+c];pixels[to+c]=(Half)(background*(1-amount)+Math.Clamp(reference-background,0,reference)*amount);}}
            else{int a=255-delta;if(a<=0)continue;float alpha=a/255f;for(int c=0;c<3;c++){byte color=(byte)Math.Clamp((black[from+2-c]*255+a/2)/a,0,255);pixels[to+c]=(Half)(linear[color]*reference*alpha+(float)pixels[to+c]*(1-alpha));}}
            pixels[to+3]=(Half)1;
        }
    }
}
