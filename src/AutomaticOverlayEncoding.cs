using System.Text.Json;
namespace FreedomSnapRec;
// Media Foundation retains Windows encoder selection for the raw-frame overlay pipeline.
internal static class AutomaticOverlayEncoding
{
    static readonly object gate=new();static readonly Dictionary<string,Task<(List<string> Options,string Log,string? ConversionTrace)>> cache=new();
    static string Key(Settings s){var file=new FileInfo(ToolPaths.For(s,"ffmpeg.exe"));return JsonSerializer.Serialize(new{Tool=X265Availability.Identity(file.FullName),Conversion=VideoEncodingOptions.Build(s),file.Length,file.LastWriteTimeUtc,s.Codec,s.Area.Width,s.Area.Height,s.Fps,s.FixedFps,s.Container,s.Quality,s.Hardware,s.H264Profile,s.H265Profile,s.H265SoftwareEncoder,s.H265Chroma,s.H265BitDepth,s.H265BFrames,s.Av1SoftwareEncoder,s.Av1Chroma,s.Av1BitDepth,s.KeyframeInterval,s.KeyframeUnit,Speed=EncodingSpeed.Identity(s),Av1Tune=Av1Tuning.Identity(s)});}
    internal static async Task<(List<string> Options,string Log,string? ConversionTrace)> Resolve(Settings settings,bool inspectH264=false)
    {
        var s=settings.Snapshot();
        string key=Key(s);
        Task<(List<string> Options,string Log,string? ConversionTrace)> task;
        lock(gate)
        {
            // A normal REC may reuse completed optional inspection, but must not
            // wait for a header reader that is irrelevant to auto recording.
            if(s.Codec=="H264" && s.KeyframeInterval>0 && !H264AdvancedOptions.Explicit(s))
            {
                string optional=key+"|optional-sps";
                if(cache.TryGetValue(optional,out var pending)
                   ? inspectH264 || pending.IsCompletedSuccessfully
                   : inspectH264 && !cache.ContainsKey(key))
                    key=optional;
            }
            task=PrepareLocked(s,key,inspectH264);
        }
        try{var plan=await task.ConfigureAwait(false);return (new(plan.Options),plan.Log,plan.ConversionTrace);}
        catch{lock(gate){if(cache.TryGetValue(key,out var current)&&ReferenceEquals(current,task))cache.Remove(key);}throw;}
    }
    static Task<(List<string> Options,string Log,string? ConversionTrace)> PrepareLocked(Settings s,string key,bool inspectH264)
    {
        if(cache.TryGetValue(key,out var task))return task;
        if(cache.Count>=8)foreach(var old in cache.Where(e=>e.Value.IsCompleted).Select(e=>e.Key).ToArray())cache.Remove(old);
        return cache[key]=Task.Run(async()=>
        {
            using var tools=ToolPaths.Use(s);string log="";
            bool avoidHardware=AmdHevcSize.AvoidAutomaticHardware(s);if(avoidHardware)log=L.T("hevc.amdAutomaticSize",AmdHevcSize.MinWidth,AmdHevcSize.MinHeight)+"\n";
            foreach(bool hardware in s.Hardware&&!avoidHardware?new[]{true,false}:new[]{false})
            {
                var options=new List<string>{"-c:v",s.Codec=="HEVC"?"hevc_mf":"h264_mf","-vf","scale=in_range=full:out_range=tv:out_color_matrix=bt709","-colorspace","bt709","-color_primaries","bt709","-color_trc","bt709","-color_range","tv","-pix_fmt","nv12","-rate_control","quality","-quality",QualityOptions.WindowsQuality(s.Quality).ToString(),"-hw_encoding",hardware?"1":"0"};
                H264AdvancedOptions.Apply(options,s);H265AdvancedOptions.Apply(options,s);RecordingPadding.Apply(options,s);var size=RecordingPadding.EncodedSize(s.Area.Size);
                if(H265AdvancedOptions.Explicit(s))
                {
                    try
                    {
                        var hevcProbe=await H265Inspection.Probe(s,options).ConfigureAwait(false);log+=(hardware?"Hardware MF: ":"Software MF: ")+hevcProbe.Log+"\n";
                        await H265AdvancedOptions.CheckAutomaticConversion(s).ConfigureAwait(false);
                        options.AddRange(s.FixedFps||s.Container=="avi"?new[]{"-fps_mode","cfr","-r",s.Fps.ToString(),"-enc_time_base:v","1:"+s.Fps}:new[]{"-fps_mode","passthrough","-enc_time_base:v","1:10000"});return(options,log,null);
                    }
                    catch(Exception error){log+=(hardware?"Hardware MF: ":"Software MF: ")+error.Message+"\n";continue;}
                }
                var args=new List<string>{"-hide_banner","-v",H264AdvancedOptions.Explicit(s)?"info":"error","-nostdin","-f","lavfi","-i",$"color=c=black:s={size.Width}x{size.Height}:r={s.Fps}","-frames:v","3","-an"};args.AddRange(options);if(H264AdvancedOptions.Explicit(s))args.AddRange(["-bsf:v","trace_headers"]);args.AddRange(["-f","null","-"]);
                var result=await RecordingSession.RunFfmpeg(args,15).ConfigureAwait(false);log+=(hardware?"Hardware MF: ":"Software MF: ")+result.Log+"\n";
                if(result.Code==0&&H264AdvancedOptions.Matches(s,result.Log))
                {
                    var trace=await VideoEncodingOptions.CheckAutomaticConversion(s,inspectH264).ConfigureAwait(false);
                    if(s.Codec=="AV1" && Av1Inspection.Completed(s)?.IsCompletedSuccessfully!=true)
                        await Av1Inspection.Probe(s,VideoEncodingOptions.Build(s)).ConfigureAwait(false);
                    options.AddRange(s.FixedFps||s.Container=="avi"?new[]{"-fps_mode","cfr","-r",s.Fps.ToString(),"-enc_time_base:v","1:"+s.Fps}:new[]{"-fps_mode","passthrough","-enc_time_base:v","1:10000"});return(options,log,trace);
                }
            }
            throw new IOException(log);
        });
    }
    internal static void Invalidate(Settings s)
    {
        string key=Key(s);
        lock(gate){cache.Remove(key);cache.Remove(key+"|optional-sps");}
        if(s.Codec=="AV1")Av1Inspection.Forget(s);
    }
}
