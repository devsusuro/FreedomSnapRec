using System.Collections.Concurrent;
namespace FreedomSnapRec;
// Observations describe actual encoded SPS output, never a guessed encoder default.
internal static class H264Inspection
{
    internal sealed record Result(string Profile,int Chroma,string Log);
    static readonly ConcurrentDictionary<string,Task<Result>> cache=new();
    static readonly SemaphoreSlim serial=new(1,1);
    static string Key(Settings s)=>EncoderPreflight.Identity(s)+"|"+s.EncodingMode+"|"+s.Hardware+"|"+s.KeyframeInterval+"|"+s.H264Chroma;
    internal static Task<Result>? Completed(Settings s)=>AdvancedOptionWarmup.Completed(cache,Key(s));
    internal static Task<Result> Inspect(Settings settings)
    {
        var s=settings.Snapshot();string key=Key(s);
        lock(cache)
        {
            foreach(var entry in cache.Where(e=>e.Value.IsFaulted&&e.Value.Exception?.GetBaseException() is not InvalidOperationException).ToArray())cache.TryRemove(entry.Key,out _);
            if(cache.Count>64)foreach(var entry in cache.Where(e=>e.Value.IsCompleted).Take(8).ToArray())cache.TryRemove(entry.Key,out _);
            return cache.GetOrAdd(key,_=>Task.Run(async()=>
            {
                await serial.WaitAsync().ConfigureAwait(false);
                try
                {
                    using var tools=ToolPaths.Use(s);List<string> options;
                    if(s.EncodingMode=="Automatic")
                    {
                        var automatic=await AutomaticOverlayEncoding.Resolve(s,inspectH264:true).ConfigureAwait(false);
                        // Use only the final encoder's headers, never the intermediate MF profile.
                        if(s.KeyframeInterval>0 && automatic.ConversionTrace is string trace)
                        {
                            var observed=H264AdvancedOptions.ProfileName(trace)??throw new InvalidOperationException(L.T("advanced.autoUnknown"));
                            return new Result(observed,H264AdvancedOptions.Field(trace,"chroma_format_idc")??1,trace);
                        }
                        options=s.KeyframeInterval>0?VideoEncodingOptions.Build(s):automatic.Options;
                    }
                    else options=DirectEncoderOptions.Build(s);
                    options=new List<string>(options);int bsf=options.IndexOf("-bsf:v");if(bsf<0)options.AddRange(["-bsf:v","trace_headers"]);else options[bsf+1]+=",trace_headers";
                    var size=RecordingPadding.EncodedSize(s.Area.Size);var args=new List<string>{"-hide_banner","-nostdin","-f","lavfi","-i",$"testsrc2=s={size.Width}x{size.Height}:r={s.Fps},format=bgra","-frames:v",H264BFrames.Value(s)>0?"32":"3","-an"};args.AddRange(options);args.AddRange(["-f","null","-"]);
                    var result=await RecordingSession.RunFfmpeg(args,20).ConfigureAwait(false);
                    if(result.Code!=0 && s.EncodingMode=="Automatic" && s.KeyframeInterval>0 && !H264AdvancedOptions.Explicit(s))
                        throw new InvalidOperationException(L.T("advanced.autoUnknown"));
                    if(result.Code!=0)throw new InvalidOperationException(L.T("encoder.initializeError",H264AdvancedOptions.Encoder(s))+result.Log);
                    H264AdvancedOptions.Verify(s,result.Log);
                    string profile=H264AdvancedOptions.ProfileName(result.Log)??throw new InvalidOperationException(L.T("advanced.autoUnknown"));
                    return new Result(profile,H264AdvancedOptions.Field(result.Log,"chroma_format_idc")??1,result.Log);
                }
                finally{serial.Release();}
            }));
        }
    }
}
