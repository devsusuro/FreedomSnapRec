using System.Globalization;
namespace FreedomSnapRec;
internal sealed record HdrAmdOptions(Size Size,int Fps,Hdr10Metadata Metadata,int Qp=18,string Preset="balanced")
{
    static readonly string[] Colors=["-color_primaries","bt2020","-color_trc","smpte2084","-colorspace","bt2020nc","-color_range","tv","-chroma_sample_location","center"];
    internal void Validate()
    {
        HdrColorPipeline.FrameBytes(Size);Metadata.Validate();
        if(Fps is <1 or >240||Qp is <0 or >51||Preset is not ("speed" or "balanced" or "quality"))throw new ArgumentException("Invalid HDR AMD encoding options.");
    }
    internal List<string> Arguments(string output)
    {
        Validate();var args=new List<string>{"-hide_banner","-nostdin","-n","-f","rawvideo","-pixel_format","p010le","-video_size",$"{Size.Width}x{Size.Height}","-framerate",Fps.ToString(CultureInfo.InvariantCulture)};
        args.AddRange(Colors);
        // These are INPUT-side options in the bundled FFmpeg 9 build. They attach
        // HDR side data to raw frames, unlike stage1's already-tagged video input.
        args.AddRange(["-mastering_display",Metadata.MasterDisplay,"-content_light",Metadata.ContentLight,"-i","pipe:0","-map","0:v:0","-an","-c:v","hevc_amf","-pix_fmt","p010le","-bitdepth","10","-profile:v","main10","-usage","transcoding","-quality",Preset,"-preanalysis","false","-rc","cqp","-qp_i",Qp.ToString(CultureInfo.InvariantCulture),"-qp_p",Qp.ToString(CultureInfo.InvariantCulture),"-g",(Fps*2).ToString(CultureInfo.InvariantCulture)]);
        args.AddRange(Colors);args.Add(output);return args;
    }
    internal List<string> FinalizeArguments(string input,string output)
    {
        Validate();string extension=Path.GetExtension(output).ToLowerInvariant();if(extension is not (".mp4" or ".mkv"))throw new ArgumentException("The HDR AMD path currently supports MP4 and MKV.");
        var args=new List<string>{"-hide_banner","-nostdin","-n","-i",input,"-map","0:v:0","-an","-c:v","copy","-bsf:v","hevc_metadata=chroma_sample_loc_type=1"};
        args.AddRange(Colors);if(extension==".mp4")args.AddRange(["-movflags","+faststart"]);args.Add(output);return args;
    }
}
internal sealed class HdrAmdWriter:HdrFrameWriter
{
    internal HdrAmdWriter(string ffmpeg,string output,HdrAmdOptions options):base(ffmpeg,output,options.Size,"hevc_amf",options.Arguments,true,options.FinalizeArguments){}
}
