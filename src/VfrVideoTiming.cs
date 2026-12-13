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
        // A re-encoder may omit durations even before the final packet. A zero
        // duration makes Matroska use one nominal frame past the stop time.
        int codec=args.LastIndexOf("-c:v");
        if(container is "mkv" or "webm" && codec>=0 && codec+1<args.Count && args[codec+1]!="copy")
        {
            // A zero-duration predecessor can also outlast the terminal sample.
            string remaining=$"max(1,round({seconds}/TB)-PTS)";
            string unknown=$"if(eq(NEXT_PTS,NOPTS)*eq(NEXT_DTS,NOPTS),{remaining},if(gt(NEXT_PTS,PTS),min(NEXT_PTS-PTS,{remaining}),DURATION))";
            duration=$"if(not(eq(PTS,NOPTS))*lte(DURATION,0),{unknown},{duration})";
        }
        string filter=$"setts=pts=PTS:dts=DTS:duration='{duration}'";
        int index=args.LastIndexOf("-bsf:v");
        if(index<0)args.AddRange(["-bsf:v",filter]);
        else args[index+1]+=","+filter;
    }
}
