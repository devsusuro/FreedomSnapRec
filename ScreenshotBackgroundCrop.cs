namespace FreedomSnapRec;
using System.Numerics;

internal static class ScreenshotBackgroundCrop
{
    sealed class ColorNode
    {
        internal int Color,Count,Total;internal ColorNode? Left,Right;
        internal readonly int[] Min=new int[3],Max=new int[3];
    }
    static int Channel(int color,int axis)=>(color>>(axis*8))&255;
    static ColorNode? Build((int Color,int Count)[] colors,int start,int count,int depth)
    {
        if(count==0)return null;int axis=depth%3;
        Array.Sort(colors,start,count,Comparer<(int Color,int Count)>.Create((a,b)=>Channel(a.Color,axis).CompareTo(Channel(b.Color,axis))));
        int mid=start+count/2;var node=new ColorNode{Color=colors[mid].Color,Count=colors[mid].Count};
        node.Left=Build(colors,start,mid-start,depth+1);node.Right=Build(colors,mid+1,start+count-mid-1,depth+1);node.Total=node.Count+(node.Left?.Total??0)+(node.Right?.Total??0);
        for(int a=0;a<3;a++){node.Min[a]=Math.Min(Channel(node.Color,a),Math.Min(node.Left?.Min[a]??255,node.Right?.Min[a]??255));node.Max[a]=Math.Max(Channel(node.Color,a),Math.Max(node.Left?.Max[a]??0,node.Right?.Max[a]??0));}
        return node;
    }
    static bool Similar(int a,int b,int tolerance)=>Math.Abs(Channel(a,0)-Channel(b,0))<=tolerance&&Math.Abs(Channel(a,1)-Channel(b,1))<=tolerance&&Math.Abs(Channel(a,2)-Channel(b,2))<=tolerance;
    static int CountNear(ColorNode? node,int color,int tolerance)
    {
        if(node is null)return 0;bool inside=true;
        for(int axis=0;axis<3;axis++){int c=Channel(color,axis);if(node.Max[axis]<c-tolerance||node.Min[axis]>c+tolerance)return 0;inside&=node.Min[axis]>=c-tolerance&&node.Max[axis]<=c+tolerance;}
        if(inside)return node.Total;
        return (Similar(node.Color,color,tolerance)?node.Count:0)+CountNear(node.Left,color,tolerance)+CountNear(node.Right,color,tolerance);
    }
    internal static Rectangle FindBounds(byte[] pixels,Size size,int tolerance=12,int minimumPercent=50)
    {
        int w=size.Width,h=size.Height;var full=new Rectangle(Point.Empty,size);
        if(w<2||h<2||pixels.LongLength!=(long)w*h*4)return full;
        tolerance=Math.Clamp(tolerance,0,100);minimumPercent=Math.Clamp(minimumPercent,10,100);
        int maximumSpread=2*tolerance;
        bool CouldMatchOneColor(int start,int stride,int length)
        {
            int bMin=255,gMin=255,rMin=255,bMax=0,gMax=0,rMax=0;
            int samples=Math.Min(length,16);
            for(int i=0;i<samples;i++)
            {
                int position=(int)((long)i*(length-1)/(samples-1));
                int at=start+position*stride;
                int blue=pixels[at],green=pixels[at+1],red=pixels[at+2];
                bMin=Math.Min(bMin,blue);bMax=Math.Max(bMax,blue);
                gMin=Math.Min(gMin,green);gMax=Math.Max(gMax,green);
                rMin=Math.Min(rMin,red);rMax=Math.Max(rMax,red);
                if(bMax-bMin>maximumSpread||gMax-gMin>maximumSpread||rMax-rMin>maximumSpread)return false;
            }
            return true;
        }
        // When no outer edge can match a background color, no crop can start.
        int rowBytes=w*4;
        if(!CouldMatchOneColor(0,4,w)&&!CouldMatchOneColor((h-1)*rowBytes,4,w)&&
           !CouldMatchOneColor(0,rowBytes,h)&&!CouldMatchOneColor((w-1)*4,rowBytes,h))return full;
        int ColorAt(int x,int y){int i=(y*w+x)*4;return pixels[i]|pixels[i+1]<<8|pixels[i+2]<<16;}
        var histogram=new Dictionary<int,int>();
        void Add(int x,int y){int color=ColorAt(x,y);histogram[color]=histogram.GetValueOrDefault(color)+1;}
        for(int x=0;x<w;x++){Add(x,0);Add(x,h-1);}
        for(int y=1;y<h-1;y++){Add(0,y);Add(w-1,y);}
        int perimeter=2*w+2*h-4,bestCount=0,background=0;
        long minimumCount=((long)perimeter*minimumPercent+99)/100;
        if(histogram.Count>=256)
        {
            bool CornerCanSupportBackground(int corner)
            {
                int count=0;
                foreach(var (color,frequency) in histogram)
                    if(Similar(corner,color,maximumSpread)&&(count+=frequency)>=minimumCount)return true;
                return false;
            }
            // Each possible first edge includes the upper-left or lower-right
            // corner. Any matching perimeter pixel must be within twice the tolerance.
            if(!CornerCanSupportBackground(ColorAt(0,0))&&!CornerCanSupportBackground(ColorAt(w-1,h-1)))return full;
        }
        var colors=histogram.Select(p=>(Color:p.Key,Count:p.Value)).ToArray();var tree=Build(colors,0,colors.Length,0);
        // Count all outer pixels, including each corner once. Search every unique
        // edge color; tree bounds keep color-range queries independent of image area.
        foreach(var candidate in histogram){int count=CountNear(tree,candidate.Key,tolerance);if(count>bestCount){bestCount=count;background=candidate.Key;}}
        if(bestCount<minimumCount)return full;
        // Only RGB participates, so the alpha lane accepts every byte value.
        uint low=0,high=0xff000000;
        for(int c=0;c<3;c++)
        {
            int value=Channel(background,c);
            low|=(uint)Math.Max(0,value-tolerance)<<(8*c);
            high|=(uint)Math.Min(255,value+tolerance)<<(8*c);
        }
        var lo=Vector.AsVectorByte(new Vector<uint>(low));
        var hi=Vector.AsVectorByte(new Vector<uint>(high));
        bool RowMatches(int y,int x,int width)
        {
            int i=y*rowBytes+x*4,end=i+width*4;
            if(Vector.IsHardwareAccelerated)
                for(;i<=end-Vector<byte>.Count;i+=Vector<byte>.Count)
                {
                    var block=new Vector<byte>(pixels,i);
                    if(Vector.LessThanAny(block,lo)||Vector.GreaterThanAny(block,hi))return false;
                }
            for(;i<end;i+=4)
                if(!Similar(background,pixels[i]|pixels[i+1]<<8|pixels[i+2]<<16,tolerance))return false;
            return true;
        }
        int top=0,bottom=h,left=0,right=w;
        while(top<bottom&&RowMatches(top,0,w))top++;if(top==bottom)return full;
        while(bottom>top&&RowMatches(bottom-1,0,w))bottom--;
        // Rows outside this range already match the background across the whole image.
        bool Column(int x){for(int y=top;y<bottom;y++)if(!Similar(background,ColorAt(x,y),tolerance))return false;return true;}
        const int stripeWidth=64;
        bool StripeMatches(int x)
        {
            for(int y=top;y<bottom;y++)if(!RowMatches(y,x,stripeWidth))return false;
            return true;
        }
        if(Vector.IsHardwareAccelerated)
        {
            while(right-left>=stripeWidth&&StripeMatches(left))left+=stripeWidth;
            while(right-left>=stripeWidth&&StripeMatches(right-stripeWidth))right-=stripeWidth;
        }
        while(left<right&&Column(left))left++;while(right>left&&Column(right-1))right--;
        return Rectangle.FromLTRB(left,top,right,bottom);
    }
}
