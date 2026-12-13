namespace FreedomSnapRec;

internal static class QualityOptions
{
    internal static int Qp(int quality)=>(int)Math.Round(51-Math.Clamp(quality,0,100)*.5,MidpointRounding.AwayFromZero);
    internal static int RangeMin(int qp)=>Math.Max(1,qp-4);
    internal static int RangeMax(int qp)=>Math.Min(51,qp+4);
    internal static int OpenH264Min(Settings settings)=>settings.QpMode=="Fixed"?Qp(settings.Quality):QpRangeOptions.Bounds(settings).Min;
    internal static int OpenH264Max(Settings settings)=>settings.QpMode=="Fixed"?Qp(settings.Quality):QpRangeOptions.Bounds(settings).Max;
    internal static int WindowsQuality(int quality)=>Math.Clamp(quality,1,100);
}
