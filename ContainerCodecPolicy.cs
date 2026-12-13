namespace FreedomSnapRec;
internal static class ContainerCodecPolicy
{
    internal static readonly string[] Formats=["mp4","mkv","webm","avi"];
    internal static readonly string[] Codecs=["H264","HEVC","VP9","AV1","MPEG4","FFV1","UtVideo"];
    internal static bool Supports(string codec,string container)=>Codecs.Contains(codec)&&container switch
    {
        "mp4"=>codec is not ("FFV1" or "UtVideo"),
        "mkv"=>true,
        "webm"=>codec is "VP9" or "AV1",
        "avi"=>codec is "H264" or "MPEG4" or "FFV1" or "UtVideo",
        _=>false
    };
    internal static string Select(string codec,string container)=>Supports(codec,container)?codec:Codecs.First(c=>Supports(c,container));
    internal static void Validate(Settings s)
    {
        if(s.CaptureTarget is not ("Audio" or "Webcam")&&s.Mode!="소리만"&&!Supports(s.Codec,s.Container))throw new InvalidOperationException(L.T("format.codecMismatch"));
    }
}
