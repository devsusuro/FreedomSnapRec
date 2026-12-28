namespace FreedomSnapRec;
internal static class AudioEncodingOptions
{
    internal static readonly string[] Codecs=["AAC","Opus","MP3","FLAC","PCM"];
    internal const int DefaultBitrate=128;
    // Lossless codecs keep the hidden choice so that returning to AAC or MP3 does not change it.
    internal static string[] BitrateChoices(string codec)=>codec is "AAC" or "MP3"||Lossless(codec)?["64","96","128","160","192","256","320"]:["64","96","128","160","192"];
    // Lossless codecs are saved as 16-bit audio and have no bitrate setting.
    internal static bool Lossless(string codec)=>codec is "PCM" or "FLAC";
    internal static bool AudioOnly(Settings s)=>s.Mode=="소리만"||s.CaptureTarget=="Audio";
    internal static bool Supports(string codec,string container,bool audioOnly=false)=>audioOnly?Codecs.Contains(codec):container switch
    {
        "mp4"=>codec!="FLAC"&&Codecs.Contains(codec), // FLAC in MP4 has limited player and editor support.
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
    internal static string AudioOnlyExtension(string codec)=>codec switch{"AAC"=>".m4a","MP3"=>".mp3","Opus"=>".ogg","FLAC"=>".flac","PCM"=>".wav",_=>throw new InvalidOperationException(L.T("audio.invalidCodec"))};
    internal static string Encoder(string codec)=>codec switch{"AAC"=>"aac","MP3"=>"libmp3lame","Opus"=>"libopus","FLAC"=>"flac","PCM"=>"pcm_s16le",_=>throw new InvalidOperationException(L.T("audio.invalidCodec"))};
    internal static void Validate(Settings s,bool container=true)
    {
        bool bitrateInvalid=!Lossless(s.AudioCodec)&&(s.Bitrate is <32 or >320||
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
        if(!Lossless(s.AudioCodec)&&!SupportsBitrate(s.AudioCodec,s.SampleRate,layout.Channels,s.Bitrate))
            throw new InvalidOperationException(L.T("audio.invalidSettings"));
    }
    internal static List<string> Build(Settings s,AudioChannelLayout layout)
    {
        Validate(s,false);
        ValidateLayout(s,layout);
        var args=new List<string>{"-c:a",Encoder(s.AudioCodec),"-ar",s.SampleRate.ToString(),"-ch_layout",layout.Argument};
        if(s.AudioCodec=="Opus"&&layout.Channels>2)args.AddRange(["-mapping_family","1"]);
        // Float input would otherwise select 24-bit FLAC.
        if(s.AudioCodec=="FLAC")args.AddRange(["-sample_fmt","s16"]);
        if(!Lossless(s.AudioCodec))args.AddRange(["-b:a",s.Bitrate+"k"]);
        return args;
    }
}
