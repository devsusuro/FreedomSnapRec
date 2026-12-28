namespace FreedomSnapRec;
// Small AMD HEVC frames can hang the Radeon driver (TDR) or crash Windows. The driver's own
// capability query still reports 128x128 as supported, so it must not be used as the limit.
// AMD documents 192x128; 256x128 matches the Linux driver limit and the AMD AV1 HDR rule.
internal static class AmdHevcSize
{
    internal const int MinWidth=256,MinHeight=128;
    internal static bool TooSmall(Size area)
    {
        var size=RecordingPadding.EncodedSize(area);
        return size.Width<MinWidth||size.Height<MinHeight;
    }
    // Call before any process that would open hevc_amf, including background probes.
    internal static void Check(Settings s)
    {
        if(s.Codec=="HEVC"&&s.EncodingMode=="Direct"&&s.DirectEncoder=="AMD"&&TooSmall(s.Area.Size))
            throw new InvalidOperationException(Message(s.Area.Size));
    }
    static string Message(Size area)=>L.T("hevc.amdSize",area.Width,area.Height,MinWidth,MinHeight);
    // Windows chooses the GPU in automatic mode, so avoid hardware whenever an AMD GPU could be chosen.
    internal static bool AvoidAutomaticHardware(Settings s)=>AvoidAutomaticHardware(s,GpuInventory.Detection.GetAwaiter().GetResult());
    internal static bool AvoidAutomaticHardware(Settings s,GpuInventory.Result gpus)=>
        s.Codec=="HEVC"&&s.EncodingMode!="Direct"&&s.Hardware&&TooSmall(s.Area.Size)&&(gpus.HasAmd||gpus.Error is not null);
}