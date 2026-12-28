using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal static class HdrRecordingOptions
{
    internal static bool Enabled(Settings s)=>HdrH264Options.Enabled(s)||HdrFfv1Options.Enabled(s)||(s.H265Hdr&&s.Codec=="HEVC"&&Supported(s)||s.Vp9Hdr&&s.Codec=="VP9"||s.Av1Hdr&&s.Codec=="AV1"&&Supported(s))&&s.CaptureTarget is not ("Audio" or "Webcam");
    internal static bool Supported(Settings s)=>s.Codec switch
    {
        "H264"=>HdrH264Options.Supported(s),
        "FFV1"=>HdrFfv1Options.SupportsEncoder(s),
        "AV1"=>HdrAv1Options.Supported(s),
        "VP9"=>s.EncodingMode=="Direct"&&s.DirectEncoder=="CPU",
        "HEVC"=>s.EncodingMode=="Direct"&&(s.DirectEncoder is "AMD" or "NVIDIA"||
            s.DirectEncoder=="CPU"&&H265SoftwareOptions.Normalize(s.H265SoftwareEncoder)=="x265"),
        _=>false
    };
    internal static bool SupportsContainer(Settings s)=>s.Codec switch
    {
        "H264" or "HEVC"=>s.Container is "mp4" or "mkv",
        "AV1" or "VP9"=>s.Container is "mp4" or "mkv" or "webm",
        "FFV1"=>s.Container=="mkv",
        _=>false
    };

    internal static bool SupportsCaptureTarget(Settings s)=>s.CaptureTarget switch
    {
        "Window" or "GameWindow"=>true,
        "Rectangle" or "Display"=>s.CaptureApi is "WindowsGraphicsCapture" or "DesktopDuplication",
        _=>false
    };

    internal static void Validate(Settings s)
    {
        if(!Enabled(s))return;
        if(s.CaptureTarget=="GameWindow")GameHdrGameSource.Validate(s);
        if(!Supported(s)||!SupportsContainer(s)||!SupportsCaptureTarget(s))throw new InvalidOperationException(L.T("hdr.unsupported"));
        HdrOutputOptions.Validate(s);
        if(s.Codec=="AV1")HdrAv1Options.CheckSize(s);
        if(s.Area.Width<16||s.Area.Height<16||checked((long)s.Area.Width*s.Area.Height*8)>512L*1024*1024)throw new InvalidOperationException(L.T("resolution.invalid"));
    }
    // Template brightness values are not measured display metadata. MaxCLL/FALL remain unknown.
    internal static Hdr10Metadata Metadata=>new(1000,.0001m,0,0);
    internal static bool PacksP010(Settings s)=>(s.DirectEncoder is "AMD" or "NVIDIA")&&HdrChromaOptions.Effective(s)=="420";
    internal static List<string> Arguments(Settings s,string output,string ffv1VulkanDevice="0")
    {
        Validate(s);
        var args=s.Codec switch
        {
            "H264"=>HdrH264Options.Arguments(s,output),
            "FFV1"=>HdrFfv1Options.Arguments(s,output,ffv1VulkanDevice),
            "AV1"=>HdrAv1Options.Arguments(s,output),
            "VP9"=>HdrVp9Options.Arguments(s,output),
            _=>HevcArguments(s,output)
        };
        if(HdrOutputOptions.Hlg(s))HdrOutputOptions.ApplyHlgArguments(args);
        if(HdrOutputOptions.Plus(s)&&s.Codec!="HEVC")
        {
            if(HdrOutputOptions.EffectiveTiming(s)==HdrOutputOptions.Live)
            {
                int padding=args.IndexOf("-metadata_header_padding");
                string fileOptions="f=matroska";
                if(padding>=0){fileOptions+=":metadata_header_padding="+args[padding+1];args.RemoveRange(padding,2);}
                AddLiveOutput(args,output,fileOptions,LiveUsesNut(s)?"[f=nut:flush_packets=1]pipe:1":LiveMatroska);
            }
            else args.InsertRange(args.Count-1,["-cluster_time_limit","250","-cluster_size_limit","8388608"]);
        }
        return args;
    }

    static List<string> HevcArguments(Settings s,string output)
    {
        var args=s.DirectEncoder=="NVIDIA"?HdrNvidiaOptions.Arguments(s,output):HevcCpuOrAmdArguments(s,output);
        if(HdrOutputOptions.Plus(s))
        {
            if(s.DirectEncoder=="AMD")Set(args,"-bf","0");
            if(HdrOutputOptions.EffectiveTiming(s)==HdrOutputOptions.Live)
            {
                string live=H265BFrames.Value(s)>0
                    ?LiveMatroska
                    :"[f=hevc:bsfs=dump_extra=freq=keyframe:flush_packets=1:onfail=ignore]pipe:1";
                AddLiveOutput(args,output,"f=matroska",live);
            }
        }
        return args;
    }

    internal static void AddHdr10PlusMasteringDisplay(List<string> args)
        =>args.AddRange(["-mastering_display",Metadata.MasterDisplay]);

    const string LiveMatroska="[f=matroska:live=1:cluster_time_limit=250:cluster_size_limit=8388608:flush_packets=1]pipe:1";

    internal static bool LiveUsesNut(Settings s)=>s.Codec=="AV1"&&s.DirectEncoder=="CPU"&&Av1SoftwareOptions.Name(s)=="libaom-av1";

    static void AddLiveOutput(List<string> args,string output,string fileOptions,string live)
    {
        string file=Path.GetFileName(output).Replace("'","\\'");
        args.RemoveAt(args.Count-1);
        args.AddRange(["-flags","+global_header","-f","tee",$"[{fileOptions}]{file}|{live}"]);
    }

    static List<string> HevcCpuOrAmdArguments(Settings s,string output)
    {
        var size=RecordingPadding.EncodedSize(s.Area.Size);List<string> args;
        bool range=QpRangeOptions.Requested(s);
        int qp=QpRangeOptions.FixedZero(s)?0:QualityOptions.Qp(s.Quality);
        if(s.DirectEncoder=="AMD")
        {
            AmdHevcSize.Check(s);
            args=new HdrAmdOptions(size,s.Fps,Metadata,qp,GpuEncodingSpeed.GetFor(s,"HEVC","AMD")).Arguments(output);
            if(range)
            {
                args.RemoveRange(args.IndexOf("-qp_i"),2);
                args.RemoveRange(args.IndexOf("-qp_p"),2);
                var options=AmdQpRange.Options(s);
                for(int i=0;i<options.Count;i+=2)Set(args,options[i],options[i+1]);
            }
        }
        else
        {
            string preset=EncodingSpeed.Get(s,nameof(Settings.X265Preset));
            if(preset=="Default")preset="ultrafast";
            args=new HdrX265Options(size,s.Fps,Metadata,Preset:preset,Hlg:HdrOutputOptions.Hlg(s),Chroma:HdrChromaOptions.Effective(s)).Arguments(output);
            int index=args.IndexOf("-crf");
            int parameters=args.IndexOf("-x265-params")+1;
            int bframes=H265BFrames.Value(s);
            args[parameters]=args[parameters].Replace("bframes=0","bframes="+bframes);
            Set(args,"-bf",bframes.ToString());
            if(range)
            {
                var (min,max)=QpRangeOptions.Bounds(s);
                args[index+1]=Math.Clamp(qp,min,max).ToString();
                args[parameters]+=$":qpmin={min}:qpmax={max}";
            }
            else
            {
                args[index]="-qp";
                args[index+1]=qp.ToString();
            }
        }
        if(s.KeyframeInterval>0){int key=KeyframeOptions.Gop(s);Set(args,"-g",key.ToString());int xp=args.IndexOf("-x265-params");if(xp>=0)args[xp+1]=System.Text.RegularExpressions.Regex.Replace(args[xp+1],@"keyint=\d+","keyint="+key);}
        return DirectGpuSelection.Apply(args,s);
    }
    static void Set(List<string> a,string key,string value){int i=a.IndexOf(key);if(i<0)a.InsertRange(a.Count-1,[key,value]);else a[i+1]=value;}
    internal static byte[] Convert(byte[] fp16,Size source,bool amd,bool fullChroma=false,bool hlg=false,string chroma="420",bool packed422=false)
    {
        if(fp16.Length!=checked(source.Width*source.Height*8))throw new ArgumentException("Invalid FP16 screen frame.");
        chroma=fullChroma?"444":chroma;var encoded=RecordingPadding.EncodedSize(source);var input=MemoryMarshal.Cast<byte,Half>(fp16.AsSpan());byte[] frame;
        if(encoded==source)frame=HdrColorPipeline.FromScRgbHalf(input,source,chroma,hlg);
        else{var padded=new Half[checked(encoded.Width*encoded.Height*4)];for(int p=3;p<padded.Length;p+=4)padded[p]=(Half)1;for(int y=0;y<source.Height;y++)input.Slice(y*source.Width*4,source.Width*4).CopyTo(padded.AsSpan(y*encoded.Width*4));frame=HdrColorPipeline.FromScRgbHalf(padded,encoded,chroma,hlg);}
        return packed422?HdrP010.Pack422(frame,encoded):amd?HdrP010.Pack(frame,encoded):frame;
    }
}
