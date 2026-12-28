using System.Collections.Concurrent;
using System.Text.RegularExpressions;
namespace FreedomSnapRec;
internal static class H265AdvancedOptions
{
    internal static string Normalize(string value)=>value=="Main"?"Main":"Auto";
    internal static string NormalizeChroma(string value)=>value is "422" or "444"?value:"420";
    static bool UsesGpu(Settings s,string vendor)=>s.Codec=="HEVC"&&s.EncodingMode=="Direct"&&s.DirectEncoder==vendor&&s.CaptureTarget is not ("Audio" or "Webcam");
    internal static bool CanChangeFormat(Settings s)=>H265SoftwareOptions.UsesX265(s)||UsesGpu(s,"NVIDIA");
    internal static bool CanChangeDepth(Settings s)=>CanChangeFormat(s)||UsesGpu(s,"AMD");
    internal static string EffectiveChroma(Settings s)=>CanChangeFormat(s)?NormalizeChroma(s.H265Chroma):"420";
    internal static int EffectiveDepth(Settings s)=>CanChangeDepth(s)&&s.H265BitDepth==10?10:8;
    internal static string EffectiveProfile(Settings s)=>EffectiveChroma(s) switch{"422"=>UsesGpu(s,"NVIDIA")&&EffectiveDepth(s)==8?"main422-8":"main422-10","444"=>EffectiveDepth(s)==10?"main444-10":"main444-8",_=>EffectiveDepth(s)==10?"main10":Normalize(s.H265Profile)};
    internal static string ProfileDisplay(string profile)=>profile switch{"main10"=>"Main 10","main422-8"=>"Range Extensions (4:2:2 · 8 bit)","main422-10"=>"Main 4:2:2 10","main444-8"=>"Main 4:4:4","main444-10"=>"Main 4:4:4 10",_=>profile};
    internal static bool ForcedProfile(Settings s)=>EffectiveChroma(s)!="420"||EffectiveDepth(s)==10;
    internal static bool Explicit(Settings s)=>s.Codec=="HEVC"&&(H265SoftwareOptions.UsesX265(s)||ForcedProfile(s)||Normalize(s.H265Profile)=="Main"||H265BFrames.Value(s)>0);
    internal static string Encoder(Settings s)=>s.EncodingMode=="Automatic"?"hevc_mf":DirectEncoderOptions.Name(s);
    static void Set(List<string> args,string key,string value){int index=args.IndexOf(key);if(index<0){args.AddRange([key,value]);return;}args[index+1]=value;for(int i=args.Count-2;i>index;i--)if(args[i]==key)args.RemoveRange(i,2);}
    internal static List<string> Apply(List<string> args,Settings s)
    {
        int encoder=args.IndexOf("-c:v");
        if(encoder<0||args[encoder+1]=="copy")return args;
        if(args[encoder+1]=="libkvazaar")
        {
            // Kvazaar requires multiples of eight. The HEVC conformance window
            // restores the usual even display size in both recording paths.
            var size=RecordingPadding.EncodedSize(s.Area.Size);
            int right=(-size.Width)&7,bottom=(-size.Height)&7;
            if(right!=0||bottom!=0)
            {
                const string pad="pad=ceil(iw/8)*8:ceil(ih/8)*8:0:0:black";
                int filter=args.IndexOf("-vf");
                if(filter<0)args.AddRange(["-vf",pad]);
                else args[filter+1]=pad+","+args[filter+1];
                args.AddRange(["-bsf:v",$"hevc_metadata=crop_right={right}:crop_bottom={bottom}"]);
            }
        }
        if(!Explicit(s))return args;
        string chroma=EffectiveChroma(s);
        bool tenBit=EffectiveDepth(s)==10;
        if(H265SoftwareOptions.UsesX265(s))Set(args,"-pix_fmt","yuv"+chroma+"p"+(tenBit?"10le":""));
        else if(UsesGpu(s,"NVIDIA"))Set(args,"-pix_fmt",chroma switch{"422"=>tenBit?"p210le":"nv16","444"=>tenBit?"yuv444p10msble":"yuv444p",_=>tenBit?"p010le":"yuv420p"});
        else if(UsesGpu(s,"AMD")&&tenBit){Set(args,"-pix_fmt","p010le");Set(args,"-bitdepth","10");}
        if(H265BFrames.Candidate(s))Set(args,"-bf",H265BFrames.Value(s).ToString());
        string profile=EffectiveProfile(s);if(profile=="Auto")return args;
        string value=args[encoder+1] is "libkvazaar" or "hevc_mf"?"1":UsesGpu(s,"NVIDIA")&&chroma!="420"?"rext":profile=="Main"?"main":profile;
        Set(args,"-profile:v",value);return args;
    }
    internal static string? Profile(string log)=>H264AdvancedOptions.Field(log,"general_profile_idc") switch
    {
        1=>"Main",2=>"Main 10",3=>"Main Still Picture",
        4=>H264AdvancedOptions.Field(log,"chroma_format_idc") switch{2=>H264AdvancedOptions.Field(log,"bit_depth_luma_minus8")==2?"Main 4:2:2 10":"Range Extensions (4:2:2 · 8 bit)",3=>H264AdvancedOptions.Field(log,"bit_depth_luma_minus8")==2?"Main 4:4:4 10":"Main 4:4:4",_=>"Range Extensions"},_=>null
    };
    static bool All(string log,string field,int expected){var values=Regex.Matches(log,@"\b"+Regex.Escape(field)+@"\s+[^\r\n]*= (\d+)\s*(?:\r?\n|$)");return values.Count>0&&values.Cast<Match>().All(m=>int.Parse(m.Groups[1].Value)==expected);}
    internal static bool Matches(Settings s,string log)
    {
        if(!Explicit(s))return true;string chroma=EffectiveChroma(s);int depth=EffectiveDepth(s);
        return All(log,"general_profile_idc",chroma!="420"?4:depth==10?2:1)&&All(log,"chroma_format_idc",chroma=="444"?3:chroma=="422"?2:1)&&All(log,"bit_depth_luma_minus8",depth-8)&&All(log,"bit_depth_chroma_minus8",depth-8);
    }
    internal static void Verify(Settings s,string log){H265BFrames.Verify(s,log);if(!Matches(s,log))throw new InvalidOperationException(L.T("hevc.profileMismatch")+"\n"+log);}
    internal static async Task CheckAutomaticConversion(Settings s)
    {
        if(Explicit(s)&&s.EncodingMode=="Automatic"&&s.KeyframeInterval>0)await H265Inspection.Probe(s,VideoEncodingOptions.Build(s)).ConfigureAwait(false);
    }
}
internal static class H265Inspection
{
    internal sealed record Result(string Profile,string Log);
    static readonly ConcurrentDictionary<string,Task<Result>> cache=new();
    static readonly SemaphoreSlim serial=new(1,1);
    static string Key(Settings s)=>EncoderPreflight.Identity(s)+"|"+s.EncodingMode+"|"+s.Hardware+"|"+s.H265Profile+"|"+s.H265SoftwareEncoder+"|"+s.H265Chroma+"|"+s.H265BitDepth+"|"+s.H265BFrames+"|"+EncodingSpeed.Identity(s);
    internal static Task<Result>? Completed(Settings s)=>AdvancedOptionWarmup.Completed(cache,Key(s));
    internal static Task<Result> Inspect(Settings settings)
    {
        var s=settings.Snapshot();string key=Key(s);
        lock(cache)
        {
            foreach(var entry in cache.Where(e=>e.Value.IsFaulted&&e.Value.Exception?.GetBaseException() is not InvalidOperationException).ToArray())cache.TryRemove(entry.Key,out _);
            if(cache.TryGetValue(key,out var task))return task;
            if(cache.Count>64)foreach(var e in cache.Where(e=>e.Value.IsCompleted).Take(8).ToArray())cache.TryRemove(e.Key,out _);
            return cache[key]=Task.Run(async()=>
            {
                await serial.WaitAsync().ConfigureAwait(false);try
                {
                    List<string> options;if(s.EncodingMode=="Automatic"){var plan=await AutomaticOverlayEncoding.Resolve(s).ConfigureAwait(false);options=s.KeyframeInterval>0?VideoEncodingOptions.Build(s):plan.Options;}else options=DirectEncoderOptions.Build(s);
                    return await Probe(s,options).ConfigureAwait(false);
                }
                finally{serial.Release();}
            });
        }
    }
    internal static async Task<Result> Probe(Settings s,List<string> options)
    {
        AmdHevcSize.Check(s);
        // Mux first: some AMD encoders provide SPS before VPS in raw extradata.
        // Matroska normalizes the parameter-set order before trace_headers reads it.
        using var tools=ToolPaths.Use(s);string folder=Path.Combine(Path.GetTempPath(),"FreedomSnapRec-HevcProbe",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);string file=Path.Combine(folder,"probe.mkv");
        try
        {
            var size=RecordingPadding.EncodedSize(s.Area.Size);var args=new List<string>{"-hide_banner","-nostdin","-f","lavfi","-i",$"testsrc2=s={size.Width}x{size.Height}:r={s.Fps},format=bgra","-frames:v",H265BFrames.Value(s)>0?"32":"3","-an"};args.AddRange(options);args.Add(file);
            var encoded=await RecordingSession.RunFfmpeg(args,20).ConfigureAwait(false);if(encoded.Code!=0)throw new InvalidOperationException(L.T("encoder.initializeError",H265AdvancedOptions.Encoder(s))+encoded.Log);
            string filters=AmdSdrColorOptions.Applies(s)?AmdSdrColorOptions.Filter(s)+",trace_headers":"trace_headers";
            var read=await RecordingSession.RunFfmpeg(["-hide_banner","-nostdin","-i",file,"-map","0:v:0","-c:v","copy","-bsf:v",filters,"-f","null","-"],15).ConfigureAwait(false);
            if(read.Code!=0)throw new InvalidOperationException(read.Log);H265AdvancedOptions.Verify(s,read.Log);AmdSdrColorOptions.Verify(s,read.Log);
            return new(H265AdvancedOptions.Profile(read.Log)??throw new InvalidOperationException(L.T("advanced.autoUnknown")),read.Log);
        }
        finally{try{if(File.Exists(file))File.Delete(file);Directory.Delete(folder);}catch(Exception error)when(error is IOException or UnauthorizedAccessException){System.Diagnostics.Debug.WriteLine(error);}}
    }
}
