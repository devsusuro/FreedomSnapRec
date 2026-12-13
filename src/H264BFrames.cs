using System.Collections.Concurrent;
using System.Text.RegularExpressions;
namespace FreedomSnapRec;
internal static class H264BFrames
{
    internal static int Normalize(int value)=>value is >=0 and <=3?value:0;
    internal static bool Candidate(Settings s)=>s.Codec=="H264"&&s.EncodingMode=="Direct"&&s.CaptureTarget is not ("Audio" or "Webcam")&&DirectEncoderOptions.Name(s) is "libx264" or "h264_mf" or "h264_amf" or "h264_nvenc" or "h264_qsv";
    internal static bool CanChange(Settings s)=>HdrH264Options.Enabled(s)?!QpRangeOptions.FixedZero(s)||s.DirectEncoder=="NVIDIA":Candidate(s)&&!LosslessOptions.UsesVideoLossless(s)&&
        (!QpRangeOptions.FixedZero(s)||s.DirectEncoder is "AMD" or "NVIDIA")&&H264AdvancedOptions.EffectiveProfile(s)!="Baseline";
    internal static int Maximum(Settings s)=>Candidate(s)&&DirectEncoderOptions.Name(s)=="h264_mf"?2:3;
    internal static int Value(Settings s)=>CanChange(s)?Math.Min(Normalize(s.H264BFrames),Maximum(s)):0;
    internal static bool HasB(string log)=>Regex.Matches(log,@"\bslice_type\s+[^\r\n]*= (\d+)\s*(?:\r?\n|$)").Cast<Match>().Any(m=>int.Parse(m.Groups[1].Value)%5==1);
    internal static int MaximumRun(string log)
    {
        bool first=false;int run=0,max=0;
        foreach(string line in log.Split('\n'))
        {
            var mb=Regex.Match(line,@"\bfirst_mb_in_slice\s+.*= (\d+)\s*$");if(mb.Success){first=mb.Groups[1].Value=="0";continue;}
            var type=Regex.Match(line,@"\bslice_type\s+.*= (\d+)\s*$");if(!type.Success||!first)continue;
            first=false;run=int.Parse(type.Groups[1].Value)%5==1?run+1:0;max=Math.Max(max,run);
        }
        return max;
    }
    internal static void Verify(Settings s,string log){int value=Value(s);if(value>0&&(!HasB(log)||MaximumRun(log)>value))throw new InvalidOperationException(L.T("advanced.bframesMismatch"));}
    static readonly ConcurrentDictionary<string,Task<int[]>> cache=new();
    static readonly SemaphoreSlim serial=new(1,1);
    static Settings ProbeSettings(Settings settings)
    {
        var s=settings.Snapshot();s.Area=new(0,0,320,240);s.Fps=30;s.FixedFps=true;s.KeyframeInterval=0;s.Container="mp4";s.H264BFrames=0;
        // Auto with B>0 uses Main. Share their identical capability results.
        if(H264AdvancedOptions.Normalize(s.H264Profile)=="Auto")s.H264Profile="Main";return s;
    }
    static string Key(Settings s)=>EncoderPreflight.Identity(s)+"|bframes-v2";
    internal static bool TryGetSupported(Settings settings,out int[] values)
    {
        values=[0];if(!CanChange(settings))return true;
        try{if(cache.TryGetValue(Key(ProbeSettings(settings)),out var task)&&task.IsCompletedSuccessfully){values=task.Result;return true;}}catch(Exception error){System.Diagnostics.Debug.WriteLine(error);}return false;
    }
    internal static Task<int[]> Supported(Settings settings)
    {
        if(!CanChange(settings))return Task.FromResult(new[]{0});
        var s=ProbeSettings(settings);string key=Key(s);
        lock(cache)
        {
            if(cache.TryGetValue(key,out var existing))return existing;
            if(cache.Count>64)foreach(var old in cache.Where(e=>e.Value.IsCompleted).Take(12).ToArray())cache.TryRemove(old.Key,out _);
            return cache[key]=Task.Run(async()=>
            {
                await serial.WaitAsync().ConfigureAwait(false);try
                {
                    var supported=new List<int>{0};bool canRetry=false;using var tools=ToolPaths.Use(s);
                    for(int i=1;i<=Maximum(s);i++)
                    {
                        s.H264BFrames=i;
                        try{await DirectEncoderOptions.Check(s).ConfigureAwait(false);supported.Add(i);}catch(Exception error){canRetry|=error is not InvalidOperationException;System.Diagnostics.Debug.WriteLine(error);}
                    }
                    if(supported.Count==1&&canRetry)cache.TryRemove(key,out _);return supported.ToArray();
                }
                finally{serial.Release();}
            });
        }
    }
}
