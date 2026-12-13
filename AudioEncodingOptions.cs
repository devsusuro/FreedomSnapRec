namespace FreedomSnapRec;
internal static class AudioEncodingOptions
{
    internal static readonly string[] Codecs=["AAC","Opus","MP3","PCM"];
    internal const int DefaultBitrate=128;
    internal static string[] BitrateChoices(string codec)=>codec is "AAC" or "MP3"?["64","96","128","160","192","256","320"]:["64","96","128","160","192"];
    internal static bool AudioOnly(Settings s)=>s.Mode=="소리만"||s.CaptureTarget=="Audio";
    internal static bool Supports(string codec,string container,bool audioOnly=false)=>audioOnly?Codecs.Contains(codec):container switch
    {
        "mp4"=>Codecs.Contains(codec),
        "mkv"=>Codecs.Contains(codec),
        "webm"=>codec=="Opus",
        "avi"=>codec is "AAC" or "MP3" or "PCM",
        _=>false
    };
    internal static string Select(string codec,string container,bool audioOnly=false)=>Supports(codec,container,audioOnly)?codec:container=="webm"&&!audioOnly?"Opus":"AAC";
    internal static bool SupportsRate(string codec,int rate)=>codec!="Opus"||rate is 24000 or 48000;
    internal static bool SupportsBitrate(string codec,int rate,int channels,int bitrate)=>codec switch
    {
        "MP3" when rate<32000=>bitrate<=160,
        "AAC"=>channels==0||(long)bitrate*1000<=6L*rate*channels,
        _=>true
    };
    internal static string AudioOnlyExtension(string codec)=>codec switch{"AAC"=>".m4a","MP3"=>".mp3","Opus"=>".ogg","PCM"=>".wav",_=>throw new InvalidOperationException(L.T("audio.invalidCodec"))};
    internal static string Encoder(string codec)=>codec switch{"AAC"=>"aac","MP3"=>"libmp3lame","Opus"=>"libopus","PCM"=>"pcm_s16le",_=>throw new InvalidOperationException(L.T("audio.invalidCodec"))};
    internal static void Validate(Settings s,bool container=true)
    {
        bool bitrateInvalid=s.AudioCodec!="PCM"&&(s.Bitrate is <32 or >320||
            !SupportsBitrate(s.AudioCodec,s.SampleRate,s.Channels,s.Bitrate));
        if(!Codecs.Contains(s.AudioCodec)||s.SampleRate is <22050 or >48000||!AudioChannelLayout.CanSelect(s.AudioCodec,s.Channels,s.Container,AudioOnly(s))||!SupportsRate(s.AudioCodec,s.SampleRate)||bitrateInvalid)throw new InvalidOperationException(L.T("audio.invalidSettings"));
        if(container&&!Supports(s.AudioCodec,s.Container,AudioOnly(s)))throw new InvalidOperationException(L.T("audio.containerMismatch"));
    }
    internal static void ValidateLayout(Settings s,AudioChannelLayout layout)
    {
        bool containerLosesPcmLayout=s.AudioCodec=="PCM"&&!AudioOnly(s)&&layout.NeedsRouting&&
            (s.Container=="mkv"||s.Container=="mp4"&&layout.Channels==1);
        if(!AudioChannelLayout.Supports(s.AudioCodec,layout)||containerLosesPcmLayout)
            throw new InvalidOperationException(L.T("audio.unsupportedLayout",s.AudioCodec,layout.Channels,layout.Argument));
        if(s.AudioCodec!="PCM"&&!SupportsBitrate(s.AudioCodec,s.SampleRate,layout.Channels,s.Bitrate))
            throw new InvalidOperationException(L.T("audio.invalidSettings"));
    }
    internal static List<string> Build(Settings s,AudioChannelLayout layout)
    {
        Validate(s,false);
        ValidateLayout(s,layout);
        var args=new List<string>{"-c:a",Encoder(s.AudioCodec),"-ar",s.SampleRate.ToString(),"-ch_layout",layout.Argument};
        if(s.AudioCodec=="Opus"&&layout.Channels>2)args.AddRange(["-mapping_family","1"]);
        if(s.AudioCodec!="PCM")args.AddRange(["-b:a",s.Bitrate+"k"]);
        return args;
    }
}
