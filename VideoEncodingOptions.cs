namespace FreedomSnapRec;
internal static class VideoEncodingOptions
{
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
        return Av1AdvancedOptions.Apply(H265AdvancedOptions.Apply(H264AdvancedOptions.Apply(args,settings),settings),settings);
    }
}
