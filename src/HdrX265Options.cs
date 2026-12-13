using System.Globalization;
namespace FreedomSnapRec;

// Metadata is supplied explicitly by the caller; these values are not monitor measurements.
internal sealed record Hdr10Metadata(int MasteringMaxNits,decimal MasteringMinNits,int MaxContentLightLevel,int MaxFrameAverageLightLevel)
{
    internal void Validate()
    {
        if(MasteringMaxNits is <1 or >10000||MasteringMinNits<0||MasteringMinNits>=MasteringMaxNits||MasteringMinNits*10000!=decimal.Truncate(MasteringMinNits*10000)||MaxContentLightLevel is <0 or >10000||MaxFrameAverageLightLevel<0||MaxFrameAverageLightLevel>MaxContentLightLevel)throw new ArgumentException("Invalid HDR10 luminance metadata.");
    }
    internal string MasterDisplay
    {
        get{Validate();return FormattableString.Invariant($"G(8500,39850)B(6550,2300)R(35400,14600)WP(15635,16450)L({MasteringMaxNits*10000},{MasteringMinNits*10000:0})");}
    }
    internal string ContentLight=>FormattableString.Invariant($"{MaxContentLightLevel},{MaxFrameAverageLightLevel}");
}
internal sealed record HdrX265Options(Size Size,int Fps,Hdr10Metadata Metadata,int Crf=20,string Preset="veryfast",bool Lossless=false,int Threads=0,bool Hlg=false,string Chroma="420")
{
    internal void Validate()
    {
        HdrColorPipeline.FrameBytes(Size,Chroma);Metadata.Validate();
        if(Fps is <1 or >240||Crf is <0 or >51||!EncodingSpeed.Named.Contains(Preset)||Threads is <0 or >64)throw new ArgumentException("Invalid HDR x265 encoding options.");
    }
    internal List<string> Arguments(string output)
    {
        Validate();string extension=Path.GetExtension(output).ToLowerInvariant();if(extension is not (".mp4" or ".mkv"))throw new ArgumentException("The HDR x265 path currently supports MP4 and MKV.");
        var args=new List<string>{"-hide_banner","-nostdin","-n","-f","rawvideo","-pixel_format","yuv"+Chroma+"p10le","-video_size",$"{Size.Width}x{Size.Height}","-framerate",Fps.ToString(CultureInfo.InvariantCulture),"-color_primaries","bt2020","-color_trc","smpte2084","-colorspace","bt2020nc","-color_range","tv","-chroma_sample_location","center","-i","pipe:0","-map","0:v:0","-an","-c:v","libx265","-preset",Preset,"-crf",Crf.ToString(CultureInfo.InvariantCulture),"-pix_fmt","yuv"+Chroma+"p10le","-profile:v",Chroma=="420"?"main10":Chroma=="422"?"main422-10":"main444-10","-color_primaries","bt2020","-color_trc","smpte2084","-colorspace","bt2020nc","-color_range","tv","-chroma_sample_location","center"};
        string parameters="hdr10=1:repeat-headers=1:colorprim=9:transfer=16:colormatrix=9:range=limited:chromaloc=1:bframes=0:keyint="+(Fps*2).ToString(CultureInfo.InvariantCulture)+":master-display="+Metadata.MasterDisplay+":max-cll="+Metadata.ContentLight;
        if(Hlg)
        {
            for(int i=0;i<args.Count;i++)if(args[i]=="smpte2084")args[i]="arib-std-b67";
            parameters="repeat-headers=1:colorprim=9:transfer=18:colormatrix=9:range=limited:chromaloc=1:bframes=0:keyint="+(Fps*2).ToString(CultureInfo.InvariantCulture);
        }
        if(Lossless)parameters+=":lossless=1";
        if(Threads>0)parameters+=":pools="+Threads.ToString(CultureInfo.InvariantCulture)+":frame-threads="+Math.Min(2,Threads).ToString(CultureInfo.InvariantCulture);
        args.AddRange(["-x265-params",parameters]);if(extension==".mp4")args.AddRange(["-movflags","+faststart"]);args.Add(output);return args;
    }
}
