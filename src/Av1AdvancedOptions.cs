using System.Collections.Concurrent;
using System.Text.RegularExpressions;
namespace FreedomSnapRec;
internal static class Av1AdvancedOptions
{
    internal static string NormalizeChroma(string value)=>value is "422" or "444"?value:"420";
    internal static bool CanChange(Settings s)=>s.Codec=="AV1"&&s.EncodingMode=="Direct"&&s.DirectEncoder is "CPU" or "AMD" or "NVIDIA"&&s.CaptureTarget is not ("Audio" or "Webcam");
    internal static bool CanChangeBFrames(Settings s)=>CanChange(s)&&s.DirectEncoder=="NVIDIA";
    internal static int BFrames(Settings s)=>CanChangeBFrames(s)?Math.Clamp(s.Av1NvidiaBFrames,0,3):0;
    internal static bool CanChangeChroma(Settings s)=>CanChange(s)&&s.DirectEncoder=="CPU"&&Av1SoftwareOptions.Normalize(s.Av1SoftwareEncoder)!="SVT-AV1";
    internal static string EffectiveChroma(Settings s)=>CanChangeChroma(s)?NormalizeChroma(s.Av1Chroma):"420";
    internal static int EffectiveDepth(Settings s)=>CanChange(s)&&s.Av1BitDepth==10?10:8;
    internal static int ProfileId(Settings s)=>EffectiveChroma(s) switch{"444"=>1,"422"=>2,_=>0};
    internal static string ProfileName(int profile)=>profile switch{1=>"High",2=>"Professional",_=>"Main"};
    internal static string Encoder(Settings s)=>s.EncodingMode=="Automatic"||s.DirectEncoder=="CPU"?Av1SoftwareOptions.Name(s):DirectEncoderOptions.Name(s);
    internal static List<string> Apply(List<string> args,Settings s)
    {
        if(s.Codec!="AV1")return args;int encoder=args.IndexOf("-c:v");if(encoder<0||args[encoder+1] is "copy" or "h264_mf")return args;
        // Profiles are derived by the encoder from the requested format, including rav1e.
        if(s.EncodingMode=="Automatic"||s.DirectEncoder=="CPU")
        {
            string pixel="yuv"+EffectiveChroma(s)+"p"+(EffectiveDepth(s)==10?"10le":"");int index=args.IndexOf("-pix_fmt");
            if(index<0)args.AddRange(["-pix_fmt",pixel]);else args[index+1]=pixel;
        }
        if(args[encoder+1]=="av1_nvenc")
        {
            args[args.IndexOf("-pix_fmt")+1]=EffectiveDepth(s)==10?"p010le":"yuv420p";
            args[args.IndexOf("-bf")+1]=BFrames(s).ToString();
        }
        Av1AmdOptions.Apply(args,s);return args;
    }
    static bool All(string log,string name,int expected,bool optional=false)
    {
        var matches=Regex.Matches(log,@"\b"+Regex.Escape(name)+@"\s+[^\r\n]*= (\d+)\s*(?:\r?\n|$)");
        return (optional||matches.Count>0)&&matches.Cast<Match>().All(m=>int.Parse(m.Groups[1].Value)==expected);
    }
    internal static bool Matches(Settings s,string log)=>All(log,"seq_profile",ProfileId(s))&&All(log,"high_bitdepth",EffectiveDepth(s)==10?1:0)&&All(log,"twelve_bit",0,ProfileId(s)!=2||EffectiveDepth(s)!=10)&&All(log,"mono_chrome",0,true);
    internal static void Verify(Settings s,string log)
    {
        if(!Matches(s,log))throw new InvalidOperationException(L.T("av1.formatMismatch")+"\n"+log);
        if(BFrames(s)>0&&!Regex.IsMatch(log,@"\bshow_frame\s+[^\r\n]*= 0\s*$",RegexOptions.Multiline))
            throw new InvalidOperationException(L.T("av1.bframesMismatch")+"\n"+log);
    }
}
internal static class Av1Inspection
{
    internal sealed record Result(string Profile,string Log);
    static readonly ConcurrentDictionary<string,Task<Result>> cache=new();static readonly SemaphoreSlim serial=new(1,1);
    static string Key(Settings s)=>s.EncodingMode=="Automatic"
        ? System.Text.Json.JsonSerializer.Serialize(new{
            s.EncodingMode,s.Codec,s.Area.Width,s.Area.Height,s.Fps,s.Container,
            Tool=X265Availability.Identity(ToolPaths.For(s,"ffmpeg.exe")),
            Conversion=VideoEncodingOptions.Build(s)})
        : EncoderPreflight.Identity(s)+"|av1|"+s.EncodingMode+"|"+s.Av1SoftwareEncoder+"|"+s.Av1Chroma+"|"+s.Av1BitDepth+"|"+Av1Tuning.Identity(s);
    internal static Task<Result>? Completed(Settings s)=>AdvancedOptionWarmup.Completed(cache,Key(s));
    internal static void Forget(Settings s)=>cache.TryRemove(Key(s),out _);
    internal static Task<Result> Inspect(Settings settings)
    {
        var s=settings.Snapshot();string key=Key(s);
        lock(cache)
        {
            foreach(var e in cache.Where(e=>e.Value.IsFaulted&&e.Value.Exception?.GetBaseException() is not InvalidOperationException).ToArray())cache.TryRemove(e.Key,out _);
            if(cache.TryGetValue(key,out var task))return task;
            if(cache.Count>64)foreach(var e in cache.Where(e=>e.Value.IsCompleted).Take(10).ToArray())cache.TryRemove(e.Key,out _);
            return cache[key]=Task.Run(async()=>{await serial.WaitAsync().ConfigureAwait(false);try{return await Probe(s,s.EncodingMode=="Automatic"?VideoEncodingOptions.Build(s):DirectEncoderOptions.Build(s)).ConfigureAwait(false);}finally{serial.Release();}});
        }
    }
    internal static async Task<Result> Probe(Settings s,List<string> options)
    {
        using var tools=ToolPaths.Use(s);string folder=Path.Combine(Path.GetTempPath(),"FreedomSnapRec-Av1Probe",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);string file=Path.Combine(folder,"probe.mkv");
        try
        {
            var size=RecordingPadding.EncodedSize(s.Area.Size);var args=new List<string>{"-hide_banner","-nostdin","-f","lavfi","-i",$"testsrc2=s={size.Width}x{size.Height}:r={s.Fps},format=bgra","-frames:v",Av1AdvancedOptions.BFrames(s)>0?"32":"3","-an"};args.AddRange(options);args.Add(file);
            var encoded=await RecordingSession.RunFfmpeg(args,25).ConfigureAwait(false);if(encoded.Code!=0)throw new InvalidOperationException(L.T("encoder.initializeError",Av1AdvancedOptions.Encoder(s))+encoded.Log);
            var read=await RecordingSession.RunFfmpeg(["-hide_banner","-nostdin","-i",file,"-map","0:v:0","-c:v","copy","-bsf:v","trace_headers","-f","null","-"],15).ConfigureAwait(false);
            if(read.Code!=0)throw new InvalidOperationException(read.Log);Av1AdvancedOptions.Verify(s,read.Log);AmdSdrColorOptions.Verify(s,read.Log);
            return new(Av1AdvancedOptions.ProfileName(H264AdvancedOptions.Field(read.Log,"seq_profile")!.Value),read.Log);
        }
        finally{try{if(File.Exists(file))File.Delete(file);Directory.Delete(folder);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){System.Diagnostics.Debug.WriteLine(e);}}
    }
}
