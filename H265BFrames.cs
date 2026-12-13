using System.Collections.Concurrent;
using System.Text.RegularExpressions;
namespace FreedomSnapRec;
internal static class H265BFrames
{
    internal static int Normalize(int value)=>value is >=0 and <=3?value:0;
    internal static bool Candidate(Settings s)=>s.Codec=="HEVC"&&s.EncodingMode=="Direct"&&s.CaptureTarget is not ("Audio" or "Webcam")&&DirectEncoderOptions.Name(s) is "libx265" or "hevc_nvenc" or "hevc_qsv";
    internal static bool CanChange(Settings s)=>Candidate(s)&&
        (!QpRangeOptions.FixedZero(s)||H265SoftwareOptions.UsesX265(s)||s.DirectEncoder=="NVIDIA")&&
        !(s.DirectEncoder=="NVIDIA"&&LosslessOptions.UsesVideoLossless(s));
    internal static bool HdrCanChange(Settings s)=>CanChange(s)&&s.DirectEncoder is "CPU" or "NVIDIA";
    internal static int Maximum(Settings s)=>3;
    internal static int Value(Settings s)=>CanChange(s)?Math.Min(Normalize(s.H265BFrames),Maximum(s)):0;
    internal static bool HasB(string log)=>Regex.Matches(log,@"\bslice_type\s+[^\r\n]*= (\d+)\s*(?:\r?\n|$)").Cast<Match>().Any(m=>int.Parse(m.Groups[1].Value)==0);
    internal static int MaximumRun(string log)
    {
        bool first=false;int run=0,max=0;
        foreach(string line in log.Split('\n'))
        {
            var start=Regex.Match(line,@"\bfirst_slice_segment_in_pic_flag\s+.*= (\d+)\s*$");if(start.Success){first=start.Groups[1].Value=="1";continue;}
            var type=Regex.Match(line,@"\bslice_type\s+.*= (\d+)\s*$");if(!type.Success||!first)continue;
            first=false;run=type.Groups[1].Value=="0"?run+1:0;max=Math.Max(max,run);
        }
        return max;
    }
    internal static void Verify(Settings s,string log){if(!Candidate(s))return;int value=Value(s);if(value==0?HasB(log):!HasB(log)||MaximumRun(log)>value)throw new InvalidOperationException(L.T("hevc.bframesMismatch"));}
    static readonly ConcurrentDictionary<string,Task<int[]>> cache=new();
    static readonly SemaphoreSlim serial=new(1,1);
    static Settings ProbeSettings(Settings settings)
    {
        var s=settings.Snapshot();s.Area=new(0,0,320,240);s.Fps=30;s.FixedFps=true;s.KeyframeInterval=0;s.Container="mp4";s.H265BFrames=0;
        // Both Auto and Main use the same Main-family format capabilities.
        s.H265Profile="Main";return s;
    }
    static string Key(Settings s)=>EncoderPreflight.Identity(s)+"|hevc-bframes-v1";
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
                        s.H265BFrames=i;
                        try{await DirectEncoderOptions.Check(s).ConfigureAwait(false);supported.Add(i);}catch(Exception error){canRetry|=error is not InvalidOperationException;System.Diagnostics.Debug.WriteLine(error);}
                    }
                    if(supported.Count==1&&canRetry)cache.TryRemove(key,out _);return supported.ToArray();
                }
                finally{serial.Release();}
            });
        }
    }
}
