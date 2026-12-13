using System.Globalization;

namespace FreedomSnapRec;

internal static class VfrVideoTiming
{
    internal static bool Supports(string container)=>container is "mp4" or "mkv" or "webm";

    internal static bool NeedsEndFrame(TimeSpan gap,int fps,bool mp4)
        =>gap>TimeSpan.FromMilliseconds(1)&&(!mp4||gap.TotalSeconds>=1.0/fps);

    internal static void Apply(List<string> args,string container,TimeSpan elapsed)
    {
        string seconds=elapsed.TotalSeconds.ToString("0.0000000",CultureInfo.InvariantCulture);
        // Matroska and WebM bound each frame by its presentation time. MP4
        // derives the track length from the last sample and first decoding time.
        string duration=container=="mp4"
            ? "if(eq(NEXT_PTS,NOPTS)*eq(NEXT_DTS,NOPTS)*not(eq(STARTDTS,NOPTS))*not(eq(DTS,NOPTS)),"+
                $"max(1,round({seconds}/TB)+STARTDTS-DTS),DURATION)"
            : $"if(eq(PTS,NOPTS),DURATION,min(DURATION,max(1,round({seconds}/TB)-PTS)))";
        string filter=$"setts=pts=PTS:dts=DTS:duration='{duration}'";
        int index=args.LastIndexOf("-bsf:v");
        if(index<0)args.AddRange(["-bsf:v",filter]);
        else args[index+1]+=","+filter;
    }
}
