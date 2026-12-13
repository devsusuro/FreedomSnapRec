namespace FreedomSnapRec;

internal static class X265Availability
{
    internal sealed record Support(bool X265,bool Kvazaar)
    {
        public HashSet<string> Audio {get;init;}=new(StringComparer.Ordinal);
    }
    static readonly object gate=new();
    static string? lastKey;
    static Task<Support?>? lastCheck;
    static long retryAfter;

    // Shared FFmpeg builds may keep the same launcher when avcodec changes.
    internal static string Identity(string path)
    {
        static string Stamp(string file)
        {
            var f=new FileInfo(file);
            return $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}|{f.CreationTimeUtc.Ticks}";
        }
        try
        {
            if(!File.Exists(path))return path;
            return Stamp(path)+"|"+string.Join("|",Directory.EnumerateFiles(Path.GetDirectoryName(path)!,"avcodec*.dll").Order().Select(Stamp));
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        {
            // A DLL can disappear between enumeration and reading its attributes.
            return path+"|unreadable";
        }
    }
    internal static async Task<bool?> Check(Settings s)=>(await Inspect(s).ConfigureAwait(false))?.X265;
    internal static Task<Support?> Inspect(Settings s)
    {
        try
        {
            string path=ToolPaths.For(s,"ffmpeg.exe");
            if(!File.Exists(path))return Task.FromResult<Support?>(null);
            string key=Identity(path);
            if(key.EndsWith("|unreadable",StringComparison.Ordinal))return Task.FromResult<Support?>(null);
            lock(gate)
            {
                if(key!=lastKey || lastCheck is null || lastCheck is {IsCompletedSuccessfully:true,Result:null} && Environment.TickCount64>=retryAfter)
                {
                    lastKey=key;retryAfter=Environment.TickCount64+30000;
                    lastCheck=Task.Run(()=>Probe(path));
                }
                return lastCheck;
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {return Task.FromResult<Support?>(null);}
    }
    static async Task<Support?> Probe(string path)
    {
        try
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
            string text=await FfmpegInstaller.ProbeAsync(path,"-hide_banner -encoders",timeout.Token).ConfigureAwait(false);
            bool video=false,x=false,k=false;
            var audio=new HashSet<string>(StringComparer.Ordinal);
            foreach(string line in text.Split('\n'))
            {
                var parts=line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
                if(parts.Length<2 || parts[0].Length!=6 || parts[1]=="=")continue;
                if(parts[0][0]=='A')audio.Add(parts[1]);
                if(parts[0][0]!='V')continue;
                video=true;
                x|=parts[1]=="libx265";
                k|=parts[1]=="libkvazaar";
            }
            return video||audio.Count>0?new Support(x,k){Audio=audio}:null;
        }
        catch(Exception e) when(e is IOException or System.ComponentModel.Win32Exception or OperationCanceledException or InvalidOperationException or UnauthorizedAccessException)
        {return null;}
    }
    internal static bool Needed(Settings s)=>s.CaptureTarget is not ("Audio" or "Webcam") && s.Mode!="소리만" && s.Codec=="HEVC" &&
        ((s.EncodingMode=="Direct"&&s.DirectEncoder=="CPU") || (s.EncodingMode=="Automatic"&&s.KeyframeInterval>0));
    internal static bool Available(Support? value,string sw)=>H265SoftwareOptions.Normalize(sw)=="x265"?value?.X265==true:value?.Kvazaar==true;
    // Never authorize a recording from a list obtained for a superseded tool.
    internal static async Task<Support?> ForRecording(Settings s)
    {
        for(int attempt=0;attempt<2;attempt++)
        {
            var probe=Inspect(s);
            var flags=await probe.ConfigureAwait(false);
            if(flags is null || ReferenceEquals(probe,Inspect(s)))return flags;
        }
        return null;
    }
    internal static bool UsesAudio(Settings s)=>s.Mode!="화면만" && (s.SystemAudio||s.Microphone);
    internal static void RequireAudio(string codec,Support? flags)
    {
        if(flags is null)throw new InvalidOperationException(L.T("audio.listFailed"));
        string encoder=AudioEncodingOptions.Encoder(codec);
        if(!flags.Audio.Contains(encoder))throw new InvalidOperationException(L.T("audio.encoderMissing",encoder));
    }
    internal static async Task PrepareAudio(Settings s)
    {
        if(UsesAudio(s))RequireAudio(s.AudioCodec,await ForRecording(s).ConfigureAwait(false));
        else _=Inspect(s); // A later live toggle can use the same list.
    }
    internal static void CheckAudioStart(Settings s)
    {
        if(!UsesAudio(s)){_=Inspect(s);return;}
        // MainForm already awaited discovery. A tool replacement can invalidate it.
        if(Application.MessageLoop)EnsureAudio(s);
        else PrepareAudio(s).GetAwaiter().GetResult();
    }
    internal static void EnsureAudio(Settings s)
    {
        var probe=Inspect(s);
        if(!probe.IsCompletedSuccessfully)throw new InvalidOperationException(L.T("audio.listPending"));
        RequireAudio(s.AudioCodec,probe.Result);
    }
    internal static void Ensure(Settings s)
    {
        if(Needed(s))Require(ForRecording(s).GetAwaiter().GetResult(),s.H265SoftwareEncoder);
    }
    internal static void Require(Support? value,string sw)
    {
        if(value is null)throw new InvalidOperationException(L.T("ffsetup.invalid"));
        if(!Available(value,sw))throw new InvalidOperationException(L.T(sw=="Kvazaar"?"h265sw.kvazaarUnavailable":"h265sw.unavailable"));
    }
}
