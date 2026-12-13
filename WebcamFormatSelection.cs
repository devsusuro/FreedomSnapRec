namespace FreedomSnapRec;
using System.Globalization;
internal interface IWebcamAutomaticFormat
{
    WebcamAutomaticFormat? AutomaticFormat{get;}
}

internal sealed record WebcamAutomaticFormat(IReadOnlyList<WebcamFormat> Available,WebcamFormat Selected)
{
    internal WebcamFormat Actual{get;init;}=Selected;
    internal int TargetFps{get;init;}

    internal bool Matches(Settings settings)
    {
        if(WebcamFormatSelection.Resolve(Available,settings)!=Selected)return false;
        if(Actual.Id==Selected.Id||TargetFps==settings.Fps)return true;
        // Only changes ahead of the accepted input can change the choice on a fresh open.
        IEnumerable<string> EarlierAttempts(int fps)=>WebcamFormatSelection.InputCandidates(Selected,Available,fps)
            .Select(format=>format.Id).TakeWhile(id=>id!=Actual.Id);
        var next=WebcamFormatSelection.InputCandidates(Selected,Available,settings.Fps).Select(format=>format.Id).ToArray();
        int accepted=Array.IndexOf(next,Actual.Id);
        return accepted>=0&&next.Take(accepted).SequenceEqual(EarlierAttempts(TargetFps));
    }
}

internal static class WebcamFormatSelection
{
    // Percentages describe the complete, uncropped camera fitted into the recording area.
    internal static Size RequiredSize(Size recording,Size original,int widthPercent,int heightPercent)
    {
        long recordingWidth=Math.Max(1,recording.Width),recordingHeight=Math.Max(1,recording.Height);
        long sourceWidth=Math.Max(1,original.Width),sourceHeight=Math.Max(1,original.Height);
        // Keep the fit ratio exact so an integer pixel boundary survives the final ceiling.
        bool fitWidth=recordingWidth*sourceHeight<=recordingHeight*sourceWidth;
        long numerator=fitWidth?recordingWidth:recordingHeight;
        long denominator=(fitWidth?sourceWidth:sourceHeight)*100;

        int ScaledAxis(int pixels,int percent)
        {
            if(pixels<=0||percent<=0)return 1;
            Int128 scaled=(Int128)pixels*numerator*percent;
            return (int)Int128.Min(int.MaxValue,(scaled+denominator-1)/denominator);
        }

        return new Size(ScaledAxis(original.Width,widthPercent),ScaledAxis(original.Height,heightPercent));
    }
    internal static WebcamFormat? Choose(IEnumerable<WebcamFormat> available,Size required,int fps)
        =>ChooseBySize(available,_=>required,fps);

    static WebcamFormat? ChooseBySize(IEnumerable<WebcamFormat> available,Func<WebcamFormat,Size> sizeFor,int fps)
    {
        var formats=available.Where(Supported).ToArray();
        var fitting=formats.Where(format=>
        {
            var required=sizeFor(format);
            return format.Width>=required.Width&&format.Height>=required.Height;
        }).ToArray();
        var ordered=fitting.Length>0?fitting.OrderBy(f=>(long)f.Width*f.Height):formats.OrderByDescending(f=>(long)f.Width*f.Height);
        return ordered.ThenBy(f=>RateDistance(f,fps)).ThenBy(f=>f.Encoding=="mjpeg"?0:1)
            .ThenBy(f=>Math.Abs(f.Rate-fps)).ThenBy(f=>f.Id,StringComparer.Ordinal).Select(f=>RequestRate(f,fps)).FirstOrDefault();
    }
    static bool Supported(WebcamFormat f)=>f.Width>0&&f.Height>0&&f.Width%2==0&&f.Height%2==0&&
        (long)f.Width*f.Height<=256L*1024*1024/4&&f.Rate>0;
    static bool CanRequestRate(WebcamFormat f,int fps)=>f.RateRange is {} range&&
        WebcamFormat.ParseRate(range.Min)<fps&&fps<WebcamFormat.ParseRate(range.Max);
    static double RateDistance(WebcamFormat f,int fps)=>CanRequestRate(f,fps)?0:Math.Abs(f.Rate-fps);
    static WebcamFormat RequestRate(WebcamFormat format,int fps)
    {
        if(!CanRequestRate(format,fps)||format.Rate==fps)return format;
        string fallback=format.Rate<1&&format.RateRange is {} range?range.Max:format.Fps;
        return format with{Fps=fps.ToString(CultureInfo.InvariantCulture),FallbackRate=fallback,RateRange=null};
    }
    internal static IEnumerable<WebcamFormat> InputCandidates(WebcamFormat preferred,IReadOnlyList<WebcamFormat>? available,int? targetFps)
    {
        yield return preferred;
        var reported=(available??[]).Where(format=>format.Width==preferred.Width&&format.Height==preferred.Height);
        var alternatives=reported.Where(format=>format.Rate>=1||format.AdvertisedFixedRate&&format.Rate>0);
        if(preferred.FallbackRate is {} fallback)
            alternatives=alternatives.Prepend(preferred with{Fps=fallback,FallbackRate=null});
        if(targetFps is {} target)
            alternatives=reported.Where(format=>CanRequestRate(format,target)).Select(format=>RequestRate(format,target)).Concat(alternatives);
        foreach(var alternative in alternatives
            .Where(format=>format.Kind!=preferred.Kind||format.Encoding!=preferred.Encoding||format.Rate!=preferred.Rate)
            .DistinctBy(format=>(format.Kind,format.Encoding,format.Rate))
            .OrderBy(format=>format.Rate<1).ThenBy(format=>Math.Abs(format.Rate-(targetFps??preferred.Rate))))
            yield return alternative;
    }
    internal static WebcamFormat? Resolve(IReadOnlyList<WebcamFormat> formats,Settings s)
    {
        int height=s.WebcamKeepAspect?s.WebcamSize:s.WebcamHeightSize;
        return ChooseBySize(formats,format=>RequiredSize(s.Area.Size,new Size(format.Width,format.Height),s.WebcamSize,height),s.Fps);
    }
}
