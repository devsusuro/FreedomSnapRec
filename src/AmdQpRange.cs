using System.Collections.Concurrent;
namespace FreedomSnapRec;
internal static class AmdQpRange
{
    static readonly ConcurrentDictionary<string,string> disabled=new(StringComparer.OrdinalIgnoreCase);
    internal static event Action? SupportChanged;
    static string Identity(Settings s,string? codec=null)
    {
        var file=new FileInfo(ToolPaths.For(s,"ffmpeg.exe"));
        return file.FullName+"|"+(file.Exists?file.Length:0)+"|"+(file.Exists?file.LastWriteTimeUtc.Ticks:0)+"|"+(codec??s.Codec)+"|"+s.DirectGpuDevice+"|"+GpuEncodingSpeed.GetFor(s,codec??s.Codec,"AMD");
    }
    internal static bool Candidate(Settings s)=>s.EncodingMode=="Direct"&&s.Codec is "H264" or "HEVC"&&s.DirectEncoder=="AMD"&&s.CaptureTarget is not ("Audio" or "Webcam");
    internal static string? DisabledReason(Settings s,string? codec=null)=>disabled.GetValueOrDefault(Identity(s,codec));
    internal static bool Available(Settings s,string? codec=null)=>DisabledReason(s,codec) is null;
    internal static bool Requested(Settings s)=>Candidate(s)&&s.QpMode=="Range"&&Available(s);
    internal static void Disable(Settings s,string reason){disabled[Identity(s)]=reason;SupportChanged?.Invoke();}
    internal static List<string> Options(Settings s)
    {
        var (min,max)=QpRangeOptions.Bounds(s);
        long bitrate=QpRangeOptions.TargetBitrate(s);
        var args=new List<string>{"-rc","vbr_peak","-b:v",bitrate.ToString(),"-maxrate",(bitrate*2).ToString(),"-bufsize",(bitrate*4).ToString()};
        if(s.Codec=="H264")args.AddRange(["-qmin",min.ToString(),"-qmax",max.ToString(),"-frame_skipping","0"]);
        else args.AddRange(["-min_qp_i",min.ToString(),"-max_qp_i",max.ToString(),"-min_qp_p",min.ToString(),"-max_qp_p",max.ToString(),"-skip_frame","0"]);
        args.AddRange(["-quality",GpuEncodingSpeed.GetFor(s,s.Codec,"AMD"),"-vbaq","0","-preanalysis","0"]);return args;
    }
    // Fall back only if the same encoder passes with its original fixed-QP path.
    // Keep the user's Range preference; disable range for this tool in this process.
    internal static async Task CheckWithFallback(Settings s,Func<Settings,Task> check)
    {
        // A blocked size is not an encoder failure; do not retry it with fixed QP.
        AmdHevcSize.Check(s);
        bool range=Requested(s);
        try{await check(s).ConfigureAwait(false);}
        catch(Exception error)when(range&&error is not OperationCanceledException)
        {
            var fixedSettings=s.Snapshot();fixedSettings.QpMode="Fixed";
            QpRangeOptions.Set(fixedSettings,QpRangeOptions.Get(fixedSettings) with{FixedZero=false});
            try{await check(fixedSettings).ConfigureAwait(false);}
            catch(Exception fixedError){throw new InvalidOperationException(L.T("qp.amdBothFailed")+Environment.NewLine+error.Message+Environment.NewLine+fixedError.Message,error);}
            Disable(s,error.Message);
        }
    }
}
