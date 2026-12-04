using System.Globalization;
namespace FreedomSnapRec;
// AV1 HDR uses the selected CPU encoder or a hardware P010 path.
// All paths signal native CICP; static mastering data is always in the container.
internal static class HdrAv1Options
{
    internal static bool Supported(Settings s)=>s.Codec=="AV1"&&s.EncodingMode=="Direct"&&(s.DirectEncoder is "AMD" or "CPU" or "NVIDIA");
    internal static bool AllowsRangeZero(Settings s)=>s.DirectEncoder=="CPU"&&Av1SoftwareOptions.Name(s)=="libaom-av1"&&!Av1Tuning.Read(s).LowLatency;
    internal static bool Available(Settings s)=>Supported(s)&&(s.Container is "mp4" or "mkv" or "webm")&&HdrRecordingOptions.SupportsCaptureTarget(s);
    internal static void CheckSize(Settings s){var size=RecordingPadding.EncodedSize(s.Area.Size);if(s.DirectEncoder=="AMD"&&(size.Width<256||size.Height<128||size.Width%64!=0||size.Height%16!=0))throw new InvalidOperationException(L.T("av1.hdrAmdSize"));if(size.Width<64||size.Height<64)throw new InvalidOperationException(L.T("av1.hdrSmall"));}
    internal static List<string> Arguments(Settings s,string output)
    {
        if(!s.Av1Hdr||!Supported(s))throw new InvalidOperationException(L.T("hdr.unsupported"));HdrRecordingOptions.Validate(s);CheckSize(s);
        if(s.Fps is <1 or >240)throw new ArgumentOutOfRangeException(nameof(s.Fps));
        if(Path.GetExtension(output).ToLowerInvariant() is not (".mkv" or ".webm"))throw new ArgumentException("AV1 HDR encoder sources must use Matroska or WebM.");
        if(s.DirectEncoder=="AMD")return AmdArguments(s,output);
        if(s.DirectEncoder=="NVIDIA")return HdrNvidiaOptions.Arguments(s,output);
        var size=RecordingPadding.EncodedSize(s.Area.Size);HdrColorPipeline.FrameBytes(size);
        var args=new List<string>{"-hide_banner","-nostdin","-n","-f","rawvideo","-pixel_format",HdrChromaOptions.Planar(s),"-video_size",$"{size.Width}x{size.Height}","-framerate",s.Fps.ToString(CultureInfo.InvariantCulture),"-color_primaries","bt2020","-color_trc","smpte2084","-colorspace","bt2020nc","-color_range","tv","-chroma_sample_location","center"};
        if(Av1SoftwareOptions.Normalize(s.Av1SoftwareEncoder)!="SVT-AV1")args.AddRange(["-mastering_display",HdrRecordingOptions.Metadata.MasterDisplay]);
        args.AddRange(["-i","pipe:0","-map","0:v:0","-an"]);
        args.AddRange(Av1SoftwareOptions.Build(s));
        if(Av1SoftwareOptions.Normalize(s.Av1SoftwareEncoder)=="SVT-AV1")
        {
        // Merge with tuning options instead of adding a second dictionary option.
        string master=FormattableString.Invariant($"mastering-display=G(0.17,0.797)B(0.131,0.046)R(0.708,0.292)WP(0.3127,0.329)L({HdrRecordingOptions.Metadata.MasteringMaxNits},{HdrRecordingOptions.Metadata.MasteringMinNits})");
        string parameters="color-primaries=9:transfer-characteristics="+(HdrOutputOptions.Hlg(s)?"18":"16")+":matrix-coefficients=9:color-range=0:chroma-sample-position=0"+(HdrOutputOptions.Hlg(s)?"":":"+master);
        int at=args.IndexOf("-svtav1-params");if(at>=0)args[at+1]+=':'+parameters;else args.AddRange(["-svtav1-params",parameters]);
        }
        args.AddRange(["-pix_fmt",HdrChromaOptions.Planar(s),"-profile:v",HdrChromaOptions.Profile(s).ToString(),"-color_primaries","bt2020","-color_trc","smpte2084","-colorspace","bt2020nc","-color_range","tv","-chroma_sample_location","center"]);
        if(Av1SoftwareOptions.UsesSvtAllIntra(s))args.AddRange(["-g","1"]);
        else if(s.KeyframeInterval>0)KeyframeOptions.Add(args,s);else args.AddRange(["-g",(s.Fps*2).ToString(),"-force_key_frames","expr:gte(t,n_forced*2)"]);
        args.AddRange(["-fps_mode","cfr","-r",s.Fps.ToString(),"-enc_time_base:v","1:"+s.Fps,"-metadata_header_padding",HdrMatroskaMetadata.Padding.ToString()]);args.Add(output);return args;
    }
    internal static void UpdateMetadata(string path,Settings s)
    {
        HdrMatroskaMetadata.ApplyAv1(path,HdrRecordingOptions.Metadata);
        if(s.DirectEncoder=="AMD")HdrMatroskaMetadata.NormalizeAmdAv1(path,HdrRecordingOptions.Metadata);
    }
    static List<string> AmdArguments(Settings s,string output)
    {
        var size=RecordingPadding.EncodedSize(s.Area.Size);int qp=Math.Clamp(51-s.Quality*49/100,2,49);
        string[] colors=["-color_primaries","bt2020","-color_trc","smpte2084","-colorspace","bt2020nc","-color_range","tv","-chroma_sample_location","center"];
        var args=new List<string>{"-hide_banner","-nostdin","-n","-f","rawvideo","-pixel_format","p010le","-video_size",$"{size.Width}x{size.Height}","-framerate",s.Fps.ToString(CultureInfo.InvariantCulture)};
        args.AddRange(colors);args.AddRange(["-mastering_display",HdrRecordingOptions.Metadata.MasterDisplay,"-i","pipe:0","-map","0:v:0","-an","-c:v","av1_amf","-pix_fmt","p010le","-bitdepth","10","-profile:v","main","-align","64x16","-quality",Av1AmdOptions.Quality(s.Av1AmdQuality),"-preanalysis","false","-rc","cqp","-qp_i",qp.ToString(),"-qp_p",qp.ToString(),"-async_depth",Av1AmdOptions.Depth(s.Av1AmdAsyncDepth).ToString()]);
        string usage=Av1AmdOptions.Usage(s.Av1AmdUsage);args.AddRange(["-usage",usage=="Default"?"transcoding":usage]);args.AddRange(colors);
        if(s.KeyframeInterval>0)KeyframeOptions.Add(args,s);else args.AddRange(["-g",(s.Fps*2).ToString(),"-force_key_frames","expr:gte(t,n_forced*2)"]);
        args.AddRange(["-forced_idr","1","-fps_mode","cfr","-r",s.Fps.ToString(),"-enc_time_base:v","1:"+s.Fps,"-metadata_header_padding",HdrMatroskaMetadata.Padding.ToString()]);args.Add(output);return DirectGpuSelection.Apply(args,s);
    }
    internal static List<string> Mp4Copy(Settings s,string input,string output)
    {
        var args=new List<string>{"-hide_banner","-nostdin","-n","-i",input,"-map","0:v:0","-an","-c:v","copy","-tag:v","av01"};Mp4OutputOptions.Add(args,s);args.Add(output);return args;
    }
}
internal sealed class HdrAv1Writer(string ffmpeg,string file,Settings s):HdrFrameWriter(ffmpeg,file,RecordingPadding.EncodedSize(s.Area.Size),s.DirectEncoder=="CPU"?Av1SoftwareOptions.Name(s):DirectEncoderOptions.Name(s),output=>HdrRecordingOptions.Arguments(s,output),packP010:HdrRecordingOptions.PacksP010(s),chroma:HdrChromaOptions.Effective(s),hlg:HdrOutputOptions.Hlg(s),finalize:Path.GetExtension(file).Equals(".mp4",StringComparison.OrdinalIgnoreCase)?(input,output)=>HdrAv1Options.Mp4Copy(s,input,output):null)
{
    protected override void UpdateMetadata(string path){if(!HdrOutputOptions.Hlg(s))HdrAv1Options.UpdateMetadata(path,s);}
}
