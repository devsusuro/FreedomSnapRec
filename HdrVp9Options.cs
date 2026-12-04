using System.Globalization;
namespace FreedomSnapRec;

// Profile 2, 10-bit 4:2:0 and PQ/BT.2020. Mastering values are a template,
// not display measurements; metadata is added to the reserved container header.
internal static class HdrVp9Options
{
    internal static bool Available(Settings s)=>s.Codec=="VP9"&&HdrRecordingOptions.Supported(s)&&(s.Container is "mp4" or "webm" or "mkv")&&HdrRecordingOptions.SupportsCaptureTarget(s);
    internal static List<string> Arguments(Settings s,string output)
    {
        if(s.Codec!="VP9"||!s.Vp9Hdr)throw new ArgumentException("VP9 HDR must be explicitly enabled.");
        HdrRecordingOptions.Validate(s);Vp9Options.Validate(s);
        // Encoded sources stay Matroska/WebM. MP4 is a stream-copy finishing pass.
        if(Path.GetExtension(output).ToLowerInvariant() is not (".mkv" or ".webm"))throw new ArgumentException("VP9 HDR encoder sources must use Matroska or WebM.");
        var size=RecordingPadding.EncodedSize(s.Area.Size);HdrColorPipeline.FrameBytes(size);
        var args=new List<string>{"-hide_banner","-nostdin","-n","-f","rawvideo","-pixel_format",HdrChromaOptions.Planar(s),"-video_size",$"{size.Width}x{size.Height}","-framerate",s.Fps.ToString(CultureInfo.InvariantCulture),"-color_primaries","bt2020","-color_trc","smpte2084","-colorspace","bt2020nc","-color_range","tv","-chroma_sample_location","center","-i","pipe:0","-map","0:v:0","-an"};
        args.AddRange(Vp9Options.Build(s));args.AddRange(["-metadata_header_padding",HdrMatroskaMetadata.Padding.ToString()]);args.Add(output);return args;
    }
    internal static List<string> Mp4Copy(Settings s,string input,string output)
    {
        var args=new List<string>{"-hide_banner","-nostdin","-n","-i",input,"-map","0:v:0","-an","-c:v","copy","-tag:v","vp09"};
        Mp4OutputOptions.Add(args,s);args.Add(output);return args;
    }
}
internal sealed class HdrVp9Writer(string ffmpeg,string file,Settings s):HdrFrameWriter(ffmpeg,file,RecordingPadding.EncodedSize(s.Area.Size),"libvpx-vp9",output=>HdrRecordingOptions.Arguments(s,output),chroma:HdrChromaOptions.Effective(s),hlg:HdrOutputOptions.Hlg(s),finalize:Path.GetExtension(file).Equals(".mp4",StringComparison.OrdinalIgnoreCase)?(input,output)=>HdrVp9Options.Mp4Copy(s,input,output):null)
{
    protected override void UpdateMetadata(string path){if(!HdrOutputOptions.Hlg(s))HdrMatroskaMetadata.Apply(path,HdrRecordingOptions.Metadata);}
}
