namespace FreedomSnapRec;
// Preserve the stage2 API while sharing the streaming/commit lifecycle with AMD.
internal sealed class HdrX265Writer:HdrFrameWriter
{
    internal HdrX265Writer(string ffmpeg,string output,HdrX265Options options):base(ffmpeg,output,options.Size,"libx265",options.Arguments,chroma:options.Chroma,hlg:options.Hlg){}
}
