namespace FreedomSnapRec;
internal static class RecordingPadding
{
    internal static bool Needed(Size size)=>(size.Width&1)!=0||(size.Height&1)!=0;
    internal static Size EncodedSize(Size size)=>new(checked(size.Width+(size.Width&1)),checked(size.Height+(size.Height&1)));
    internal static string Notice(Size size)
    {
        bool x=(size.Width&1)!=0,y=(size.Height&1)!=0;
        return x||y?L.T(x&&y?"recording.padBoth":x?"recording.padWidth":"recording.padHeight"):"";
    }
    internal static List<string> Apply(List<string> options,Settings s)
    {
        if(!Needed(s.Area.Size))return options;
        // Pad RGB pixels before color conversion. Keep the capture rectangle and overlays unchanged.
        const string pad="pad=ceil(iw/2)*2:ceil(ih/2)*2:0:0:black";
        int filter=options.IndexOf("-vf");if(filter>=0)options[filter+1]=pad+","+options[filter+1];else options.AddRange(["-vf",pad]);return options;
    }
}
