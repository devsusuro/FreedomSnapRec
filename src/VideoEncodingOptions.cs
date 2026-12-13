namespace FreedomSnapRec;
internal static class VideoEncodingOptions
{
    internal static async Task<string?> CheckAutomaticConversion(Settings s,bool inspectH264=false)
    {
        if(s.EncodingMode!="Automatic"||s.Codec=="AV1"||s.KeyframeInterval<=0 && s.Codec is ("H264" or "HEVC"))return null;
        using var tools=ToolPaths.Use(s);var size=RecordingPadding.EncodedSize(s.Area.Size);
        var args=new List<string>{"-hide_banner","-nostdin","-f","lavfi","-i",$"testsrc2=s={size.Width}x{size.Height}:r={s.Fps}","-frames:v","3","-an"};
        var options=Build(s);args.AddRange(options);
        bool required=H264AdvancedOptions.Explicit(s);
        bool trace=required || inspectH264 && s.Codec=="H264";
        if(trace)args.AddRange(["-bsf:v","trace_headers"]);
        args.AddRange(["-f","null","-"]);
        var result=await RecordingSession.RunFfmpeg(args,20).ConfigureAwait(false);
        // Optional SPS inspection must not prevent recording with a minimal FFmpeg build.
        if(result.Code!=0 && trace && !required)
        {
            await CheckAutomaticConversion(s).ConfigureAwait(false);
            // null means not requested. Empty means optional tracing already failed.
            return string.Empty;
        }
        if(result.Code!=0)throw new InvalidOperationException(L.T("encoder.initializeError",options[options.IndexOf("-c:v")+1])+result.Log);
        if(required)H264AdvancedOptions.Verify(s,result.Log);
        return trace?result.Log:null;
    }
    internal static List<string> Build(Settings settings)
    {
        if(LosslessOptions.IsLossless(settings.Codec))throw new InvalidOperationException(L.T("lossless.required"));
        var args=new List<string>();
        if(settings.KeyframeInterval==0 && settings.Codec is "H264" or "HEVC")return new(){"-c:v","copy"};
        switch(settings.Codec)
        {
            case "H264":
                long bitrate=(long)Math.Clamp((double)settings.Area.Width*settings.Area.Height*settings.Fps*(.03+settings.Quality*.002),250000,100000000);
                args.AddRange(new[]{"-c:v","libopenh264","-b:v",bitrate.ToString(),"-rc_mode","quality","-qmin",QualityOptions.OpenH264Min(settings).ToString(),"-qmax",QualityOptions.OpenH264Max(settings).ToString(),"-allow_skip_frames","0"});break;
            case "HEVC":
                args.AddRange(H265SoftwareOptions.Conversion(settings));break;
            case "AV1":
                args.AddRange(Av1SoftwareOptions.Build(settings,conversion:true));break;
            case "MPEG4":
                args.AddRange(new[]{"-c:v","mpeg4","-q:v",Math.Clamp(31-settings.Quality*29/100,2,31).ToString()});break;
            default:throw new ArgumentException(L.T("ui.163"));
        }
        KeyframeOptions.Add(args,settings);
        if(settings.Container!="avi")args.AddRange(new[]{"-fps_mode","passthrough"});
        // Preserve the millisecond PTS of adjacent frames in the intermediate Matroska file.
        if(!settings.FixedFps && VfrVideoTiming.Supports(settings.Container))args.AddRange(["-enc_time_base:v","1:1000"]);
        return Av1AdvancedOptions.Apply(H265AdvancedOptions.Apply(H264AdvancedOptions.Apply(args,settings),settings),settings);
    }
}
