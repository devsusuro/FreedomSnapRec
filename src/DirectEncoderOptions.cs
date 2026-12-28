namespace FreedomSnapRec;
internal static class DirectEncoderOptions
{
    internal static string Name(Settings s)=> Ffv1VulkanOptions.Uses(s)?"ffv1_vulkan":H264SoftwareOptions.UsesWindows(s)?"h264_mf":H264SoftwareOptions.UsesX264(s)?"libx264":H265SoftwareOptions.UsesX265(s)?"libx265":(s.DirectEncoder,s.Codec) switch
    {
        ("CPU","H264")=>"libopenh264",("CPU","HEVC")=>"libkvazaar",("CPU","AV1")=>Av1SoftwareOptions.Name(s),("CPU","VP9")=>"libvpx-vp9",("CPU","MPEG4")=>"mpeg4",
        ("CPU","FFV1")=>"ffv1",("CPU","UtVideo")=>"utvideo",
        ("AMD","H264")=>"h264_amf",("AMD","HEVC")=>"hevc_amf",("AMD","AV1")=>"av1_amf",
        ("NVIDIA","H264")=>"h264_nvenc",("NVIDIA","HEVC")=>"hevc_nvenc",("NVIDIA","AV1")=>"av1_nvenc",
        ("Intel","H264")=>"h264_qsv",("Intel","HEVC")=>"hevc_qsv",("Intel","AV1")=>"av1_qsv",
        _=>throw new InvalidOperationException(L.T("ui.157"))
    };
    internal static List<string> Build(Settings s)
    {
        var args=H264AdvancedOptions.Apply(BuildCore(s),s);
        args=H265AdvancedOptions.Apply(args,s);
        args=Av1AdvancedOptions.Apply(args,s);
        args=RecordingPadding.Apply(args,s);
        args=DirectGpuSelection.Apply(args,s);
        return AmdSdrColorOptions.Apply(args,s,encoding:true);
    }
    static List<string> BuildCore(Settings s)
    {
        if(s.Codec=="VP9")return Vp9Options.Build(s);
        if(H264SoftwareOptions.UsesWindows(s))return H264SoftwareOptions.Build(s);
        if(LosslessOptions.IsLossless(s.Codec))return LosslessOptions.Build(s);
        string encoder=Name(s);bool fixedZero=QpRangeOptions.FixedZero(s);
        int qp=fixedZero?0:s.Codec=="AV1"?Math.Clamp(51-s.Quality*49/100,2,49):QualityOptions.Qp(s.Quality);
        var args=new List<string>{"-c:v",encoder};
        if(s.DirectEncoder=="CPU")
        {
            switch(s.Codec)
            {
                case "H264" when H264SoftwareOptions.UsesX264(s):args.AddRange(H264SoftwareOptions.X264(s).Skip(2));break;
                case "H264":args.AddRange(new[]{"-b:v",((long)Math.Clamp((double)s.Area.Width*s.Area.Height*s.Fps*(.03+s.Quality*.002),250000,100000000)).ToString(),"-rc_mode","quality","-qmin",QualityOptions.OpenH264Min(s).ToString(),"-qmax",QualityOptions.OpenH264Max(s).ToString(),"-allow_skip_frames","0"});break;
                case "HEVC" when H265SoftwareOptions.UsesX265(s):args.AddRange(H265SoftwareOptions.X265(s).Skip(2));break;
                case "HEVC":args.AddRange(new[]{"-kvazaar-params",EncodingSpeed.Kvazaar(s,$"qp={qp},gop=0"+(s.KeyframeInterval>0?$",period={KeyframeOptions.Gop(s)}":""))});break;
                case "AV1":args.AddRange(Av1SoftwareOptions.Build(s).Skip(2));break;
                case "MPEG4" when QpRangeOptions.Requested(s):
                    var (min,max)=QpRangeOptions.Bounds(s);
                    args.AddRange(["-b:v",QpRangeOptions.TargetBitrate(s).ToString()]);
                    args.AddRange(QpRangeOptions.Limits(min,max));break;
                case "MPEG4":args.AddRange(new[]{"-q:v",Math.Clamp(31-s.Quality*29/100,2,31).ToString()});break;
            }
        }
        else if(AmdQpRange.Requested(s))args.AddRange(AmdQpRange.Options(s));
        else if(s.DirectEncoder=="AMD")args.AddRange(s.Codec=="AV1"?new[]{"-rc","cqp","-qp_i",qp.ToString(),"-qp_p",qp.ToString()}:new[]{"-rc","cqp","-qp_i",qp.ToString(),"-qp_p",qp.ToString()});
        else if(s.DirectEncoder=="NVIDIA")
            args.AddRange(QpRangeOptions.Requested(s)?QpRangeOptions.NvencOptions(s,qp):
                LosslessOptions.UsesVideoLossless(s)?["-tune","lossless"]:
                fixedZero?["-rc","constqp","-qp","0","-init_qpI","0","-init_qpP","0"]:
                ["-rc","constqp","-qp",qp.ToString()]);
        else args.AddRange(new[]{"-global_quality",qp.ToString(),"-look_ahead","0"});
        if(fixedZero&&s.DirectEncoder=="NVIDIA"&&(H264BFrames.Value(s)>0||H265BFrames.Value(s)>0))
            args.AddRange(["-init_qpB","0"]);
        GpuEncodingSpeed.Apply(args,s);
        args.AddRange(new[]{"-vf","scale=in_range=full:out_range=tv:out_color_matrix=bt709","-colorspace","bt709","-color_primaries","bt709","-color_trc","bt709","-color_range","tv","-pix_fmt",s.DirectEncoder=="Intel"?"nv12":"yuv420p","-bf","0"});
        KeyframeOptions.Add(args,s);
        if(s.KeyframeInterval>0&&s.DirectEncoder is "AMD" or "Intel")args.AddRange(new[]{"-forced_idr","1"});
        if(s.KeyframeInterval>0&&s.DirectEncoder=="NVIDIA")args.AddRange(new[]{"-forced-idr","1"});
        args.AddRange(s.FixedFps||s.Container=="avi"?new[]{"-fps_mode","cfr","-r",s.Fps.ToString(),"-enc_time_base:v","1:"+s.Fps}:new[]{"-fps_mode","passthrough","-enc_time_base:v","1:10000"});
        return args;
    }
    internal static async Task Check(Settings s)
    {
        AmdHevcSize.Check(s);
        if(s.Codec=="AV1"){await Av1Inspection.Probe(s,Build(s)).ConfigureAwait(false);return;}
        bool fixedZero=QpRangeOptions.FixedZero(s);
        if(H265AdvancedOptions.Explicit(s)||s.Codec=="HEVC"&&fixedZero)
        {
            var probe=await H265Inspection.Probe(s,Build(s)).ConfigureAwait(false);
            if(fixedZero)QpRangeOptions.VerifyFixedZero(s,probe.Log);
            return;
        }
        using var tools=ToolPaths.Use(s);
        var size=RecordingPadding.EncodedSize(s.Area.Size);
        bool withBFrames=H264BFrames.Value(s)>0;
        string pattern=withBFrames?"testsrc2":"color";
        var args=new List<string>{"-hide_banner","-nostdin","-f","lavfi","-i",$"{pattern}=size={size.Width}x{size.Height}:rate={s.Fps},format=bgra","-frames:v",withBFrames?"32":"3"};
        args.AddRange(Build(s));if(H264AdvancedOptions.Explicit(s)||fixedZero)args.AddRange(["-bsf:v","trace_headers"]);args.AddRange(new[]{"-f","null","-"});
        var result=await RecordingSession.RunFfmpeg(args,20).ConfigureAwait(false);
        if(result.Code!=0)throw new InvalidOperationException(L.T("encoder.initializeError",Name(s))+result.Log);
        H264AdvancedOptions.Verify(s,result.Log);
        if(fixedZero)QpRangeOptions.VerifyFixedZero(s,result.Log);
    }
}
