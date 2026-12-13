using System.Buffers;
using System.Numerics;
using System.Drawing.Imaging;
using System.Globalization;
namespace FreedomSnapRec;
internal sealed record WebcamEffectOptions(int Blur,int Mosaic,RectangleF BlurRegion,RectangleF MosaicRegion)
{
    internal static WebcamEffectOptions From(Settings s)=>new(s.WebcamBlur,s.WebcamMosaic,s.WebcamBlurRegion,s.WebcamMosaicRegion);
}
internal static class WebcamEffects
{
    const int MaxBlurRadius=256;
    const int AverageShift=32;
    static readonly ulong[] blurReciprocals=BuildBlurReciprocals();
    static ulong[] BuildBlurReciprocals()
    {
        var result=new ulong[2*MaxBlurRadius+2];
        for(uint count=1;count<result.Length;count++)
            result[count]=((1UL<<AverageShift)+count-1)/count;
        return result;
    }
    // Rounding the reciprocal up cannot cross the next integer: the error is
    // less than 255*513/2^32, below the smallest possible fractional gap, 1/513.
    static byte Average(int sum,ulong reciprocal)=>(byte)(((ulong)sum*reciprocal)>>AverageShift);
    internal static RectangleF ParseRegion(string text)
    {
        var p=text.Split(',');if(p.Length!=4)return new(0,0,1,1);
        var a=new float[4];for(int i=0;i<4;i++)if(!float.TryParse(p[i],NumberStyles.Float,CultureInfo.InvariantCulture,out a[i])||!float.IsFinite(a[i]))return new(0,0,1,1);
        float x=Math.Clamp(a[0],0,MathF.BitDecrement(1f)),y=Math.Clamp(a[1],0,MathF.BitDecrement(1f));
        return new(x,y,RegionLength(x,a[2]),RegionLength(y,a[3]));
    }
    static float RegionLength(float start,float length)
    {
        if(length<=0)return Math.Min(.001f,1-start);
        return start+length<=1f?length:1-start;
    }
    internal static string Store(RectangleF r)=>string.Join(',',new[]{r.X,r.Y,r.Width,r.Height}.Select(x=>x.ToString("R",CultureInfo.InvariantCulture)));
    internal static bool AffectsCrop(WebcamEffectOptions options,Size size,Rectangle crop)=>
        options.Blur>0&&crop.IntersectsWith(Pixels(options.BlurRegion,size.Width,size.Height))||
        options.Mosaic>0&&crop.IntersectsWith(Pixels(options.MosaicRegion,size.Width,size.Height));
    internal static Rectangle Pixels(RectangleF r,int w,int h)
    {
        int x=Math.Clamp((int)Math.Floor(PixelEdge(r.X,0,w)),0,w-1);
        int y=Math.Clamp((int)Math.Floor(PixelEdge(r.Y,0,h)),0,h-1);
        int right=Math.Clamp((int)Math.Ceiling(PixelEdge(r.X,r.Width,w)),x+1,w);
        int bottom=Math.Clamp((int)Math.Ceiling(PixelEdge(r.Y,r.Height,h)),y+1,h);
        return Rectangle.FromLTRB(x,y,right,bottom);
    }
    static double PixelEdge(float start,float length,int size)
    {
        double edge=((double)start+length)*size;
        double nearest=Math.Round(edge);
        // A normalized editor edge can differ by half a float step per component.
        double error=((double)MathF.BitIncrement(start)-start+(double)MathF.BitIncrement(length)-length)*(.5*size);
        return Math.Abs(edge-nearest)<=error?nearest:edge;
    }
    internal static void DrawCrop(Graphics graphics,Bitmap image,Rectangle destination,Rectangle crop)
    {
        if(crop==new Rectangle(Point.Empty,image.Size))
        {
            graphics.DrawImage(image,destination,crop,GraphicsUnit.Pixel);
            return;
        }
        var mapped=image.LockBits(crop,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try
        {
            using var cropped=new Bitmap(crop.Width,crop.Height,mapped.Stride,PixelFormat.Format32bppArgb,mapped.Scan0);
            using var attributes=new ImageAttributes();
            attributes.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);
            graphics.DrawImage(cropped,destination,0,0,crop.Width,crop.Height,GraphicsUnit.Pixel,attributes);
        }
        finally{image.UnlockBits(mapped);}
    }
    internal static void CopyCrop(byte[] source,byte[] destination,int width,Rectangle crop,bool packed=false)
    {
        int stride=checked(width*4),rowBytes=checked(crop.Width*4);
        int start=checked(crop.Top*stride+crop.Left*4);
        if(rowBytes==stride)
        {
            Buffer.BlockCopy(source,start,destination,packed?0:start,checked(stride*crop.Height));
            return;
        }
        for(int y=0,offset=start;y<crop.Height;y++,offset+=stride)
            Buffer.BlockCopy(source,offset,destination,packed?y*rowBytes:offset,rowBytes);
    }
    internal static unsafe void MakeOpaque(BitmapData data,int width,int height)
    {
        for(int y=0;y<height;y++)
        {
            byte* row=(byte*)data.Scan0+y*data.Stride;
            for(int x=0;x<width;x++)row[x*4+3]=255;
        }
    }
    internal static void Apply(byte[] data,int width,int height,WebcamEffectOptions options)
        =>ApplyWithinCrop(data,width,height,options,null);
    internal static void ApplyWithinCrop(byte[] data,int width,int height,WebcamEffectOptions options,Rectangle? clip)
        =>ApplyWithinCrop(data,width,height,options,clip,Point.Empty,width);
    internal static void ApplyToPackedCrop(byte[] data,int width,int height,WebcamEffectOptions options,Rectangle clip)
        =>ApplyWithinCrop(data,width,height,options,clip,new Point(-clip.X,-clip.Y),clip.Width);
    static void ApplyWithinCrop(byte[] data,int width,int height,WebcamEffectOptions options,Rectangle? clip,Point offset,int rowWidth)
    {
        Rectangle Area(RectangleF region)
        {
            var pixels=Pixels(region,width,height);
            var result=clip is {} limit?Rectangle.Intersect(pixels,limit):pixels;
            result.Offset(offset);
            return result;
        }
        if(options.Blur>0)
        {
            var area=Area(options.BlurRegion);
            if(area.Width>0&&area.Height>0)Blur(data,rowWidth,area,Math.Clamp((int)Math.Round(options.Blur*width/480.0),1,MaxBlurRadius));
        }
        if(options.Mosaic>0)
        {
            var area=Area(options.MosaicRegion);
            if(area.Width>0&&area.Height>0)Mosaic(data,rowWidth,area,Math.Max(2,(int)Math.Round(options.Mosaic*width/480.0)));
        }
    }
    static void Mosaic(byte[] data,int width,Rectangle r,int size)
    {
        if(!Vector.IsHardwareAccelerated||!BitConverter.IsLittleEndian||Math.Min(r.Width,size)<Vector<uint>.Count||
            (long)Math.Min(r.Width,size)*Math.Min(r.Height,size)>uint.MaxValue/255)
        {
            MosaicScalar(data,width,r,size);
            return;
        }
        // Four bytes per pixel, packed as AARRGGBB on little-endian machines.
        var pixels=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,uint>(data.AsSpan());
        int step=Vector<uint>.Count;
        var mask=new Vector<uint>(255u);
        var alpha=new Vector<uint>(0xff000000u);
        for(int y=r.Top;y<r.Bottom;y+=size)for(int x=r.Left;x<r.Right;x+=size)
        {
            int right=Math.Min(r.Right,x+size),bottom=Math.Min(r.Bottom,y+size);
            uint count=(uint)((right-x)*(bottom-y));
            var blue=Vector<uint>.Zero;
            var green=Vector<uint>.Zero;
            var red=Vector<uint>.Zero;
            uint b=0,g=0,rTail=0;
            for(int j=y;j<bottom;j++)
            {
                int pos=j*width+x,end=j*width+right;
                for(;pos<=end-step;pos+=step)
                {
                    var p=new Vector<uint>(pixels.Slice(pos,step));
                    blue+=p&mask;green+=(p>>8)&mask;red+=(p>>16)&mask;
                }
                for(;pos<end;pos++){uint p=pixels[pos];b+=p&255;g+=(p>>8)&255;rTail+=(p>>16)&255;}
            }
            uint color=(b+Vector.Sum(blue))/count | ((g+Vector.Sum(green))/count<<8) | ((rTail+Vector.Sum(red))/count<<16);
            var fill=new Vector<uint>(color);
            for(int j=y;j<bottom;j++)
            {
                int pos=j*width+x,end=j*width+right;
                for(;pos<=end-step;pos+=step)
                {
                    var group=pixels.Slice(pos,step);
                    ((new Vector<uint>(group)&alpha)|fill).CopyTo(group);
                }
                for(;pos<end;pos++)pixels[pos]=(pixels[pos]&0xff000000u)|color;
            }
        }
    }
    static void MosaicScalar(byte[] data,int width,Rectangle r,int size)
    {
        for(int y=r.Top;y<r.Bottom;y+=size)for(int x=r.Left;x<r.Right;x+=size)
        {
            int right=Math.Min(r.Right,x+size),bottom=Math.Min(r.Bottom,y+size),count=(right-x)*(bottom-y);long b=0,g=0,red=0;
            for(int j=y;j<bottom;j++)for(int i=x;i<right;i++){int k=(j*width+i)*4;b+=data[k];g+=data[k+1];red+=data[k+2];}
            byte averageBlue=(byte)(b/count),averageGreen=(byte)(g/count),averageRed=(byte)(red/count);
            for(int j=y;j<bottom;j++)for(int i=x;i<right;i++){int k=(j*width+i)*4;data[k]=averageBlue;data[k+1]=averageGreen;data[k+2]=averageRed;}
        }
    }
    static void Blur(byte[] data,int width,Rectangle r,int radius)
    {
        int columns=checked(r.Width*3);
        byte[] temp=ArrayPool<byte>.Shared.Rent(checked(columns*Math.Min(r.Height,2*radius+1)));
        try
        {
            int[] sums=ArrayPool<int>.Shared.Rent(columns);
            try{BlurRows(data,width,r,radius,temp,sums);}
            finally{ArrayPool<int>.Shared.Return(sums);}
        }
        finally{ArrayPool<byte>.Shared.Return(temp);}
    }
    static void Accumulate(int[] sums,byte[] rows,int start,int size,bool adding)
    {
        int i=0;
        if(Vector.IsHardwareAccelerated)
        {
            int n=Vector<int>.Count;
            for(;i<=size-Vector<byte>.Count;i+=Vector<byte>.Count)
            {
                Vector.Widen(new Vector<byte>(rows,start+i),out var lo,out var hi);
                Vector.Widen(lo,out var a,out var b);
                Vector.Widen(hi,out var c,out var d);
                Update(sums,i,Vector.AsVectorInt32(a),adding);
                Update(sums,i+n,Vector.AsVectorInt32(b),adding);
                Update(sums,i+n*2,Vector.AsVectorInt32(c),adding);
                Update(sums,i+n*3,Vector.AsVectorInt32(d),adding);
            }
        }
        for(;i<size;i++)sums[i]+=adding?rows[start+i]:-rows[start+i];

        static void Update(int[] dst,int index,Vector<int> part,bool adding)
        {
            var current=new Vector<int>(dst,index);
            (adding?current+part:current-part).CopyTo(dst,index);
        }
    }
    static void BlurRows(byte[] data,int width,Rectangle r,int radius,byte[] temp,int[] sums)
    {
        // Round each horizontal average before averaging vertically, as in the original box blur.
        int rowSize=r.Width*3;
        int firstColumns=Math.Min(r.Width,radius+1);
        int rows=Math.Min(r.Height,2*radius+1);
        // Each incoming row still contains its original pixels when it enters the window.
        static void AddRow(int y,byte[] data,int width,Rectangle r,int radius,int rows,int firstColumns,int rowSize,byte[] temp,int[] sums)
        {
            int origin=((r.Top+y)*width+r.Left)*4;
            int start=(y%rows)*rowSize,dest=start;
            int blue=0,green=0,red=0;
            for(int x=0;x<firstColumns;x++)
            {
                int pixel=origin+x*4;
                blue+=data[pixel];green+=data[pixel+1];red+=data[pixel+2];
            }
            for(int x=0;x<r.Width;x++)
            {
                int left=Math.Max(0,x-radius),right=Math.Min(r.Width-1,x+radius);
                ulong reciprocal=blurReciprocals[right-left+1];
                temp[dest++]=Average(blue,reciprocal);
                temp[dest++]=Average(green,reciprocal);
                temp[dest++]=Average(red,reciprocal);
                int remove=x-radius,add=x+radius+1;
                if(remove>=0)
                {
                    int pixel=origin+remove*4;
                    blue-=data[pixel];green-=data[pixel+1];red-=data[pixel+2];
                }
                if(add<r.Width)
                {
                    int pixel=origin+add*4;
                    blue+=data[pixel];green+=data[pixel+1];red+=data[pixel+2];
                }
            }
            Accumulate(sums,temp,start,rowSize,true);
        }
        Array.Clear(sums,0,rowSize);
        int initialRows=Math.Min(r.Height,radius+1);
        for(int row=0;row<initialRows;row++)AddRow(row,data,width,r,radius,rows,firstColumns,rowSize,temp,sums);
        for(int y=0;y<r.Height;y++)
        {
            int top=Math.Max(0,y-radius),bottom=Math.Min(r.Height-1,y+radius);
            ulong reciprocal=blurReciprocals[bottom-top+1];
            int pixel=((r.Top+y)*width+r.Left)*4;
            for(int i=0;i<rowSize;i+=3,pixel+=4)
            {
                data[pixel]=Average(sums[i],reciprocal);
                data[pixel+1]=Average(sums[i+1],reciprocal);
                data[pixel+2]=Average(sums[i+2],reciprocal);
            }
            int remove=y-radius,add=y+radius+1;
            if(remove>=0)
            {
                int start=(remove%rows)*rowSize;
                Accumulate(sums,temp,start,rowSize,false);
            }
            if(add<r.Height)AddRow(add,data,width,r,radius,rows,firstColumns,rowSize,temp,sums);
        }
    }
}
