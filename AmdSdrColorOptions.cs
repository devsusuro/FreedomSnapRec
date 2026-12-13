using System.Text.RegularExpressions;

namespace FreedomSnapRec;

internal static class AmdSdrColorOptions
{
    // AMF can signal PQ/BT.2020 for 10-bit SDR even when the output options
    // request BT.709. Correct the encoded VUI as well as the container tags.
    internal static bool Applies(Settings s)=>s.EncodingMode=="Direct"&&s.DirectEncoder=="AMD"&&
        (s.Codec=="HEVC"&&H265AdvancedOptions.EffectiveDepth(s)==10||s.Codec=="AV1"&&Av1AdvancedOptions.EffectiveDepth(s)==10)&&!HdrRecordingOptions.Enabled(s);

    internal static string Filter(Settings s)=>s.Codec=="HEVC"?
        "hevc_metadata=colour_primaries=1:transfer_characteristics=1:matrix_coefficients=1":
        "av1_metadata=color_primaries=1:transfer_characteristics=1:matrix_coefficients=1";

    internal static List<string> Apply(List<string> args,Settings s,bool encoding=false)
    {
        if(!Applies(s))return args;
        // AMF HEVC extradata can put SPS before VPS. Matroska must normalize
        // parameter-set order before hevc_metadata can parse it during final copy.
        if(encoding&&s.Codec=="HEVC")return args;
        string filter=Filter(s);
        int index=args.IndexOf("-bsf:v");
        if(index<0)args.AddRange(["-bsf:v",filter]);else args[index+1]+=","+filter;
        foreach(var pair in new[]{("-color_primaries","bt709"),("-color_trc","bt709"),("-colorspace","bt709"),("-color_range","tv")})
        {
            index=args.IndexOf(pair.Item1);
            if(index<0)args.AddRange([pair.Item1,pair.Item2]);else args[index+1]=pair.Item2;
        }
        return args;
    }

    internal static void Verify(Settings s,string headers)
    {
        if(!Applies(s))return;
        foreach(string field in new[]{s.Codec=="AV1"?"color_primaries":"colour_primaries","transfer_characteristics","matrix_coefficients"})
        {
            var matches=Regex.Matches(headers,@"\b"+field+@"\s+\d+ = (\d+)\s*(?:\r?\n|$)");
            if(matches.Count==0||matches.Cast<Match>().Any(m=>m.Groups[1].Value!="1"))
                throw new InvalidOperationException(L.T(s.Codec=="AV1"?"av1.formatMismatch":"hevc.profileMismatch")+"\nSDR BT.709: "+field+"\n"+headers);
        }
    }
}
