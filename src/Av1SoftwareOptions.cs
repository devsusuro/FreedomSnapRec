namespace FreedomSnapRec;
internal static class Av1SoftwareOptions
{
    internal static string Normalize(string value)=>value is "rav1e" or "libaom-av1"?value:"SVT-AV1";
    internal static string Name(Settings s)=>Normalize(s.Av1SoftwareEncoder) switch{"libaom-av1"=>"libaom-av1","rav1e"=>"librav1e",_=>"libsvtav1"};
    internal static bool UsesSvtAllIntra(Settings s)=>
        s.Codec=="AV1"&&Name(s)=="libsvtav1"&&(s.Av1Hdr||s.Av1BitDepth==10)&&LosslessOptions.UsesVideoLossless(s);

    internal static List<string> Build(Settings s,bool conversion=false)
    {
        int crf=Math.Clamp(63-s.Quality*60/100,0,63);
        List<string> args=Normalize(s.Av1SoftwareEncoder) switch
        {
            "libaom-av1"=>["-c:v","libaom-av1","-cpu-used",EncodingSpeed.Get(s,nameof(Settings.AomCpuUsed)),"-crf",crf.ToString(),"-b:v","0"],
            "rav1e"=>["-c:v","librav1e","-speed",EncodingSpeed.Get(s,nameof(Settings.Rav1eSpeed)),"-qp",Math.Clamp(255-s.Quality*250/100,1,255).ToString()],
            _=>["-c:v","libsvtav1","-crf",crf.ToString(),"-preset",EncodingSpeed.Svt(s,conversion)]
        };
        if(!conversion&&QpRangeOptions.Requested(s))
        {
            var (min,max)=QpRangeOptions.Bounds(s);
            if(Name(s)=="libsvtav1")
            {
                args.RemoveRange(args.IndexOf("-crf"),2);
                // SVT forwards min/max QP in bitrate mode. In uncapped CRF the limits are not applied.
                long bitrate=QpRangeOptions.TargetBitrate(s);
                args.AddRange(["-b:v",bitrate.ToString()]);
                if(Av1Tuning.Read(s).LowLatency)
                    args.AddRange(["-maxrate",bitrate.ToString(),"-bufsize",(bitrate*2).ToString()]);
            }
            else args[args.IndexOf("-crf")+1]=Math.Clamp(crf,min,max).ToString();
            args.AddRange(QpRangeOptions.Limits(min,max));
        }
        Av1Tuning.Apply(args,s,conversion);
        if(!conversion&&LosslessOptions.UsesVideoLossless(s))
        {
            args[args.IndexOf("-crf")+1]="0";
            bool svt=Name(s)=="libsvtav1";
            string option=svt?"-svtav1-params":"-aom-params";
            string parameters=UsesSvtAllIntra(s)?"lossless=1:intra-period=0":"lossless=1";
            int index=args.IndexOf(option);
            if(index<0)args.AddRange([option,parameters]);
            else args[index+1]+=":"+parameters;
            if(s.Av1Hdr&&!svt)
            {
                // The HDR test diverged from the 10-bit input with lookahead enabled.
                int lag=args.IndexOf("-lag-in-frames");
                if(lag<0)args.AddRange(["-lag-in-frames","0"]);else args[lag+1]="0";
            }
        }
        return args;
    }
}
