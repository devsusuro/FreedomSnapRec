namespace FreedomSnapRec;
internal static class WebcamFormatSelection
{
    // Percentages describe the complete, uncropped camera fitted into the recording area.
    internal static Size RequiredSize(Size recording,Size original,int widthPercent,int heightPercent)
    {
        double fit=Math.Min((double)Math.Max(1,recording.Width)/Math.Max(1,original.Width),(double)Math.Max(1,recording.Height)/Math.Max(1,original.Height));
        return new Size(Math.Max(1,(int)Math.Ceiling(original.Width*fit*widthPercent/100)),Math.Max(1,(int)Math.Ceiling(original.Height*fit*heightPercent/100)));
    }
    internal static WebcamFormat? Choose(IEnumerable<WebcamFormat> available,Size required,int fps)
    {
        var formats=available.Where(f=>f.Width>0&&f.Height>0&&f.Width%2==0&&f.Height%2==0).ToArray();
        var fitting=formats.Where(f=>f.Width>=required.Width&&f.Height>=required.Height).ToArray();
        var ordered=fitting.Length>0?fitting.OrderBy(f=>(long)f.Width*f.Height):formats.OrderByDescending(f=>(long)f.Width*f.Height);
        double Rate(WebcamFormat f)=>double.TryParse(f.Fps,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double rate)?rate:0;
        return ordered.ThenBy(f=>Math.Abs(Rate(f)-fps)).ThenBy(f=>f.Encoding=="mjpeg"?0:1).ThenBy(f=>f.Id,StringComparer.Ordinal).FirstOrDefault();
    }
    internal static WebcamFormat? Resolve(IReadOnlyList<WebcamFormat> formats,Settings s)
    {
        var reference=formats.FirstOrDefault();if(reference is null)return null;
        return Choose(formats,RequiredSize(s.Area.Size,new Size(reference.Width,reference.Height),s.WebcamSize,s.WebcamKeepAspect?s.WebcamSize:s.WebcamHeightSize),s.Fps);
    }
}
