namespace FreedomSnapRec;
internal static class KeyframeOptions
{
    internal static decimal ConvertUnit(decimal value,decimal fps,bool toFrames,decimal maximum,out bool limited)
    {
        if(fps<=0)throw new ArgumentOutOfRangeException(nameof(fps));
        if(value<=0){limited=false;return 0;}
        decimal converted=toFrames?Math.Round(value*fps,0,MidpointRounding.AwayFromZero):Math.Round(value/fps,3,MidpointRounding.AwayFromZero);
        decimal minimum=toFrames?1:.001m;
        var result=Math.Clamp(converted,minimum,maximum);limited=result!=converted;return result;
    }
    internal static bool Seconds(Settings s)=>s.KeyframeUnit!="Frames";
    internal static int Gop(Settings s)=>Math.Max(1,checked((int)decimal.Ceiling(Seconds(s)?s.KeyframeInterval*s.Fps:s.KeyframeInterval)));
    internal static void Validate(Settings s)
    {
        bool kvazaar=s.Codec=="HEVC"&&H265SoftwareOptions.Normalize(s.H265SoftwareEncoder)=="Kvazaar"&&(s.EncodingMode!="Direct"||s.DirectEncoder=="CPU");
        if(s.Mode!="소리만"&&s.CaptureTarget!="Audio"&&s.KeyframeInterval>0&&Seconds(s)&&kvazaar&&!s.FixedFps&&s.Container!="avi")throw new InvalidOperationException(L.T("keyframe.hevcVfrUnsupported"));
    }
    internal static void Add(List<string> args,Settings s)
    {
        if(s.KeyframeInterval<=0||Av1SoftwareOptions.UsesSvtAllIntra(s))return;
        Validate(s);
        bool seconds=Seconds(s);
        string interval=s.KeyframeInterval.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string expression=seconds&&!s.FixedFps&&s.Container!="avi"&&!HdrRecordingOptions.Enabled(s)
            ?$"expr:if(isnan(prev_forced_t),1,gte(t,prev_forced_t+{interval}))"
            :$"expr:gte({(seconds?"t":"n")},n_forced*{interval})";
        args.AddRange(["-g",Gop(s).ToString(),"-force_key_frames",expression]);
    }
}
