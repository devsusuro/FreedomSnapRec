namespace FreedomSnapRec;
internal static class ResolutionPresets
{
    internal static List<Size> Defaults()=>[new(480,360),new(640,480),new(1024,768),new(1280,720),new(1920,1080)];
    internal static bool Valid(Size size)=>size.Width is >=16 and <=16384&&size.Height is >=16 and <=16384;
    internal static Size FitRatio(int width,int x,int y)
    {
        var size=new Size(width,(int)Math.Round((double)width*y/x,MidpointRounding.AwayFromZero));
        if(!Valid(size))throw new ArgumentException(L.T("resolution.invalid"));return size;
    }
    internal static string Describe(Size size)
    {
        int a=size.Width,b=size.Height;while(b!=0)(a,b)=(b,a%b);
        return $"{size.Width}×{size.Height} ({size.Width/a}:{size.Height/a})";
    }
    internal static List<Size> Parse(string value)
    {
        var result=new List<Size>();foreach(string entry in value.Split(';',StringSplitOptions.RemoveEmptyEntries))
        {var n=entry.Split('x');if(n.Length==2&&int.TryParse(n[0],out int w)&&int.TryParse(n[1],out int h)&&Valid(new(w,h))&&!result.Contains(new(w,h)))result.Add(new(w,h));}
        return result;
    }
    internal static string Store(IEnumerable<Size> values)=>string.Join(';',values.Select(v=>$"{v.Width}x{v.Height}"));
}
